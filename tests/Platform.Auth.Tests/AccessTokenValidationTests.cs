using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Platform.SharedKernel.Results;
using Platform.Testing;
using Platform.Web;

namespace Platform.Auth.Tests;

/// <summary>
/// Negative tokens against the production validation parameters. The host trusts the fake issuer and then takes the
/// key of this class, so a test can sign any header and claim with the trusted private key.
/// </summary>
public sealed class AccessTokenValidationTests : IDisposable
{
    private const string AttackerUrl = "https://attacker.test/keys";

    private readonly FakeJwtIssuer _issuer = new();
    private readonly RSA _trusted = RSA.Create(2048);
    private readonly RSA _attacker = RSA.Create(2048);

    public static TheoryData<string> RejectedTokens =>
    [
        "unsigned", "forged", "tampered",
        "RS384", "RS512", "PS256", "HS256-public-key",
        "id-token", "refresh-token", "no-type",
        "jku", "x5u", "jwk",
    ];

    [Fact]
    public async Task Should_Accept_When_AccessTokenIsSignedWithTrustedKey()
    {
        await using var app = await StartAsync();

        using var response = await AuthenticationTests.SendAsync(app, AuthTestApp.ClaimsPath, TokenOf("valid"));

        // Control: the rejected tokens below differ from this one only in what their name says.
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(RejectedTokens))]
    public async Task Should_ReturnUnauthorizedProblem_When_TokenIsNotAnAcceptedAccessToken(string kind)
    {
        await using var app = await StartAsync();

        using var response = await AuthenticationTests.SendAsync(app, AuthTestApp.ClaimsPath, TokenOf(kind));

        await AssertUnauthorizedAsync(response);
    }

    [Fact]
    public async Task Should_RejectToken_When_SigningKeysCannotBeFetched()
    {
        var builder = AuthTestApp.CreateBuilder();
        using var authority = new UnreachableAuthority();
        builder.Services.Configure<JwtBearerOptions>(
            JwtBearerDefaults.AuthenticationScheme,
            options => options.BackchannelHttpHandler = authority);
        await using var app = builder.Build();
        app.UsePlatformWeb();
        app.UsePlatformAuth();
        app.MapGet(AuthTestApp.ClaimsPath, static () => TypedResults.Ok("never"));
        await app.StartAsync(TestContext.Current.CancellationToken);
        var token = _issuer.CreateTenantUserToken(Guid.NewGuid(), "acme", Guid.NewGuid());

        using var response = await AuthenticationTests.SendAsync(app, AuthTestApp.ClaimsPath, token);

        Assert.True(authority.Calls > 0);
        await AssertUnauthorizedAsync(response);
    }

    [Fact]
    public async Task Should_KeepProductionSettings_When_FakeIssuerIsTrusted()
    {
        await using var app = await AuthTestApp.StartAsync(_issuer);

        var parameters = app.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme)
            .TokenValidationParameters;

        Assert.Equal([SecurityAlgorithms.RsaSha256], parameters.ValidAlgorithms);
        Assert.Equal(JwtBearerOptionsSetup.ClockSkew, parameters.ClockSkew);
        Assert.Equal("sub", parameters.NameClaimType);
    }

    public void Dispose()
    {
        _issuer.Dispose();
        _trusted.Dispose();
        _attacker.Dispose();
    }

    private static async Task AssertUnauthorizedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        Assert.Equal(GeneralErrorCodes.Unauthorized, body.RootElement.GetProperty("code").GetString());
    }

    private async Task<WebApplication> StartAsync()
    {
        var builder = AuthTestApp.CreateBuilder();
        builder.Services.TrustFakeJwtIssuer(_issuer);
        var key = new RsaSecurityKey(_trusted.ExportParameters(includePrivateParameters: false));
        builder.Services.Configure<JwtBearerOptions>(
            JwtBearerDefaults.AuthenticationScheme,
            options => options.TokenValidationParameters.IssuerSigningKey = key);

        var app = builder.Build();
        app.UsePlatformWeb();
        app.UsePlatformAuth();
        app.MapGet(AuthTestApp.ClaimsPath, static () => TypedResults.Ok("accepted"));

        await app.StartAsync(TestContext.Current.CancellationToken);
        return app;
    }

    private string TokenOf(string kind) => kind switch
    {
        "valid" => Token(Trusted()),
        "unsigned" => Token(signing: null),
        "forged" => Token(Rs256(_attacker)),
        "tampered" => Tampered(),
        "RS384" => Token(Signing(_trusted, SecurityAlgorithms.RsaSha384)),
        "RS512" => Token(Signing(_trusted, SecurityAlgorithms.RsaSha512)),
        "PS256" => Token(Signing(_trusted, SecurityAlgorithms.RsaSsaPssSha256)),
        // Key confusion: the public key, which everybody knows, used as the HMAC secret.
        "HS256-public-key" => Token(new SigningCredentials(
            new SymmetricSecurityKey(_trusted.ExportSubjectPublicKeyInfo()),
            SecurityAlgorithms.HmacSha256)),
        "id-token" => Token(Trusted(), type: "ID"),
        "refresh-token" => Token(Trusted(), type: "Refresh"),
        "no-type" => Token(Trusted(), type: null),
        "jku" => Token(Rs256(_attacker), header: new() { ["jku"] = AttackerUrl }),
        "x5u" => Token(Rs256(_attacker), header: new() { ["x5u"] = AttackerUrl }),
        "jwk" => Token(Rs256(_attacker), header: new() { ["jwk"] = PublicJwk(_attacker) }),
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    private SigningCredentials Trusted() => Rs256(_trusted);

    private static SigningCredentials Rs256(RSA key) => Signing(key, SecurityAlgorithms.RsaSha256);

    private static SigningCredentials Signing(RSA key, string algorithm) => new(new RsaSecurityKey(key), algorithm);

    private static Dictionary<string, object> PublicJwk(RSA key)
    {
        var parameters = key.ExportParameters(includePrivateParameters: false);
        return new Dictionary<string, object>
        {
            ["kty"] = "RSA",
            ["n"] = Base64UrlEncoder.Encode(parameters.Modulus),
            ["e"] = Base64UrlEncoder.Encode(parameters.Exponent),
        };
    }

    // A valid token whose payload was swapped for another one: the signature no longer matches.
    private string Tampered()
    {
        var original = Token(Trusted()).Split('.');
        var other = Token(Trusted()).Split('.');
        return $"{original[0]}.{other[1]}.{original[2]}";
    }

    private static string Token(
        SigningCredentials? signing,
        string? type = "Bearer",
        Dictionary<string, object>? header = null)
    {
        var claims = new Dictionary<string, object> { ["sub"] = Guid.NewGuid().ToString() };
        if (type is not null)
        {
            claims["typ"] = type;
        }

        var now = TimeProvider.System.GetUtcNow().UtcDateTime;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = FakeJwtIssuer.Issuer,
            Audience = FakeJwtIssuer.Audience,
            NotBefore = now,
            Expires = now.AddMinutes(5),
            Claims = claims,
            AdditionalHeaderClaims = header,
            SigningCredentials = signing,
        });
    }

    private sealed class UnreachableAuthority : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            throw new HttpRequestException("Authority unreachable");
        }
    }
}
