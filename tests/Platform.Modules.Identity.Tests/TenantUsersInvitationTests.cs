using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Platform.Modules.Identity.Users;

namespace Platform.Modules.Identity.Tests;

/// <summary>The calls of an invitation, against answers scripted in order.</summary>
public sealed class TenantUsersInvitationTests
{
    private const string Base = "http://keycloak:8080/admin/realms/platform/";
    private const string TenantId = "6f1f5c1e-6a53-4a0b-9d0c-2a3f4b5c6d7e";
    private const string UserId = "11111111-2222-3333-4444-555555555555";
    private const string Hidden = "hidden-body-text";

    private const string Create = "POST users";
    private const string Search = "GET users?email=ana%2Bx%40acme.test&exact=true";
    private const string Tenants = $"GET organizations/members/{UserId}/organizations";
    private const string Join = $"POST organizations/{TenantId}/members";
    private const string Leave = $"DELETE organizations/{TenantId}/members/{UserId}";
    private const string Update = $"PUT users/{UserId}";

    private const string Representation =
        """{"username":"ana\u002Bx@acme.test","email":"ana\u002Bx@acme.test","emailVerified":false,"enabled":true,"""
        + "\"firstName\":\"Ana\",\"lastName\":\"Rojas\",\"requiredActions\":[\"UPDATE_PASSWORD\",\"VERIFY_EMAIL\"],"
        + "\"attributes\":{\"locale\":[\"es\"],\"zoneinfo\":[\"America/La_Paz\"]}}";

    private const string Abandoned = $$"""
        [{"id":"{{UserId}}","email":"ana+x@acme.test","enabled":true,"createdTimestamp":0,
        "requiredActions":["VERIFY_EMAIL","UPDATE_PASSWORD"]}]
        """;

    private static readonly NewTenantUser _user = new("ana+x@acme.test", "Ana", "Rojas", "es", "America/La_Paz");

    [Fact]
    public async Task AddAsync_NewEmail_CreatesThePendingUserAndJoinsTheTenant()
    {
        var keycloak = new Script(Created(), new(HttpStatusCode.Created), new(HttpStatusCode.OK, "[{}]"));

        Assert.Equal(Guid.Parse(UserId), await AddAsync(keycloak));

        Assert.Equal([Create, Join, Tenants], keycloak.Calls);
        Assert.Equal([Representation, $"\"{UserId}\"", ""], keycloak.Bodies);
    }

    [Fact]
    public async Task AddAsync_UserOfAFailedInvitation_JoinsThatUserAndReplacesItsData()
    {
        var keycloak = new Script(
            new(HttpStatusCode.Conflict),
            new(HttpStatusCode.OK, Abandoned.Replace("ana+x", "Ana+X", StringComparison.Ordinal)),
            new(HttpStatusCode.OK, "[]"),
            new(HttpStatusCode.Created),
            new(HttpStatusCode.OK, "[{}]"),
            new(HttpStatusCode.NoContent));

        Assert.Equal(Guid.Parse(UserId), await AddAsync(keycloak));

        Assert.Equal([Create, Search, Tenants, Join, Tenants, Update], keycloak.Calls);
        Assert.Equal(Representation, keycloak.Bodies[^1]);
    }

    /// <summary>No user, another email, no pending credential, disabled.</summary>
    [Theory]
    [InlineData("ana+x", "ana+x", true)]
    [InlineData("ana+x", "ana", false)]
    [InlineData("UPDATE_PASSWORD", "CONFIGURE_TOTP", false)]
    [InlineData("\"enabled\":true", "\"enabled\":false", false)]
    public async Task AddAsync_UserThatIsNotAbandoned_ReturnsNullWithoutAChange(
        string text,
        string replacement,
        bool nothingFound)
    {
        var keycloak = new Script(
            new(HttpStatusCode.Conflict),
            new(HttpStatusCode.OK, nothingFound ? "[]" : Abandoned.Replace(text, replacement, StringComparison.Ordinal)));

        Assert.Null(await AddAsync(keycloak));
        Assert.Equal([Create, Search], keycloak.Calls);
    }

    [Fact]
    public async Task AddAsync_PendingUserWithATenant_ReturnsNullWithoutAChange()
    {
        var keycloak = new Script(
            new(HttpStatusCode.Conflict),
            new(HttpStatusCode.OK, Abandoned),
            new(HttpStatusCode.OK, "[{}]"));

        Assert.Null(await AddAsync(keycloak));
        Assert.Equal([Create, Search, Tenants], keycloak.Calls);
    }

    [Fact]
    public async Task AddAsync_ParallelInvitationOfAnotherTenant_LeavesAndReturnsNull()
    {
        var keycloak = new Script(
            Created(),
            new(HttpStatusCode.Created),
            new(HttpStatusCode.OK, "[{},{}]"),
            new(HttpStatusCode.NoContent));

        Assert.Null(await AddAsync(keycloak));
        Assert.Equal([Create, Join, Tenants, Leave], keycloak.Calls);
    }

    [Fact]
    public async Task AddAsync_ParallelInvitationOfTheSameTenant_ReturnsNull()
    {
        var keycloak = new Script(Created(), new(HttpStatusCode.Conflict));

        Assert.Null(await AddAsync(keycloak));
        Assert.Equal([Create, Join], keycloak.Calls);
    }

    [Theory]
    [InlineData("create", HttpStatusCode.BadRequest)]
    [InlineData("location", HttpStatusCode.Created)]
    [InlineData("search", HttpStatusCode.Forbidden)]
    public async Task AddAsync_UnexpectedAnswerBeforeTheJoin_ThrowsWithTheStatus(string step, HttpStatusCode status)
    {
        var failure = new Answer(status, Hidden);
        var search = step == "search";
        var keycloak = search ? new Script(new(HttpStatusCode.Conflict), failure) : new Script(failure);

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => AddAsync(keycloak));

        AssertFailure(exception, status);
        Assert.Equal(search ? [Create, Search] : [Create], keycloak.Calls);
    }

    /// <summary>The call that fails, from the join on. Without a status there is no answer: a timeout.</summary>
    [Theory]
    [InlineData("join", HttpStatusCode.ServiceUnavailable)]
    [InlineData("join", null)]
    [InlineData("check", HttpStatusCode.OK)]
    [InlineData("check", HttpStatusCode.InternalServerError)]
    [InlineData("check", null)]
    [InlineData("update", HttpStatusCode.BadRequest)]
    [InlineData("update", null)]
    public async Task AddAsync_FailureFromTheJoinOn_LeavesTheTenantAndThrows(string step, HttpStatusCode? status)
    {
        var failure = new Answer(status, Hidden);
        Answer[] answers = step switch
        {
            "join" => [failure],
            "check" => [new(HttpStatusCode.Created), failure],
            _ => [new(HttpStatusCode.Created), new(HttpStatusCode.OK, "[{}]"), failure],
        };
        string[] calls = [Join, Tenants, Update];
        var keycloak = new Script([.. Adoption, .. answers, new(HttpStatusCode.NoContent)]);

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => AddAsync(keycloak));

        AssertFailure(exception, status);
        Assert.Equal([Create, Search, Tenants, .. calls[..answers.Length], Leave], keycloak.Calls);
        Assert.Empty(keycloak.Logged);
    }

    [Fact]
    public async Task AddAsync_FailedJoinLeftNoMembership_ThrowsTheFailureOfTheJoin()
    {
        var keycloak = new Script(
            Created(),
            new(HttpStatusCode.ServiceUnavailable, Hidden),
            new(HttpStatusCode.NotFound));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => AddAsync(keycloak));

        AssertFailure(exception, HttpStatusCode.ServiceUnavailable);
        Assert.Equal([Create, Join, Leave], keycloak.Calls);
        Assert.Empty(keycloak.Logged);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "500")]
    [InlineData(null, "(null)")]
    public async Task AddAsync_LeavingFails_ThrowsAndLogsTheIds(HttpStatusCode? status, string logged)
    {
        var keycloak = new Script(
            Created(),
            new(HttpStatusCode.Created),
            new(HttpStatusCode.OK, "[{},{}]"),
            new(status, Hidden));

        var exception = await Assert.ThrowsAnyAsync<Exception>(() => AddAsync(keycloak));

        AssertFailure(exception, status);
        Assert.Equal([Create, Join, Tenants, Leave], keycloak.Calls);
        Assert.Equal(
            (LogLevel.Error, $"User {UserId} of a failed invitation may still be a member of tenant {TenantId}, identity provider status {logged}"),
            Assert.Single(keycloak.Logged));
    }

    [Fact]
    public async Task AddAsync_RequestAbortedDuringTheJoin_StillChecksAndReplacesTheData()
    {
        using var request = new CancellationTokenSource();
        var keycloak = new Script(
            [.. Adoption, new(HttpStatusCode.Created), new(HttpStatusCode.OK, "[{}]"), new(HttpStatusCode.NoContent)])
        {
            AbortedAtJoin = request,
        };

        Assert.Equal(Guid.Parse(UserId), await keycloak.Users.AddAsync(Guid.Parse(TenantId), _user, request.Token));

        Assert.True(request.IsCancellationRequested);
        Assert.Equal([Create, Search, Tenants, Join, Tenants, Update], keycloak.Calls);
    }

    [Fact]
    public async Task SendInvitationAsync_User_AsksForTheEmailWithTheSettings()
    {
        var keycloak = new Script(new Answer(HttpStatusCode.NoContent));

        await SendInvitationAsync(keycloak);

        Assert.Equal(
            [$"PUT users/{UserId}/execute-actions-email?client_id=the%20app&redirect_uri=https%3A%2F%2Fapp.test%2F%3Fa%3D1%26b&lifespan=5400"],
            keycloak.Calls);
        Assert.Equal(["""["UPDATE_PASSWORD","VERIFY_EMAIL"]"""], keycloak.Bodies);
    }

    [Fact]
    public async Task SendInvitationAsync_UnexpectedAnswer_ThrowsWithTheStatus()
    {
        var keycloak = new Script(new Answer(HttpStatusCode.InternalServerError, Hidden));

        var exception = await Assert.ThrowsAsync<HttpRequestException>(() => SendInvitationAsync(keycloak));

        AssertFailure(exception, HttpStatusCode.InternalServerError);
    }

    /// <summary>The answers before the join, for the user that a failed invitation left.</summary>
    private static Answer[] Adoption =>
        [new(HttpStatusCode.Conflict), new(HttpStatusCode.OK, Abandoned), new(HttpStatusCode.OK, "[]")];

    private static Answer Created() => new(HttpStatusCode.Created, Location: $"{Base}users/{UserId}");

    private static Task<Guid?> AddAsync(Script keycloak) =>
        keycloak.Users.AddAsync(Guid.Parse(TenantId), _user, TestContext.Current.CancellationToken);

    private static Task SendInvitationAsync(Script keycloak) =>
        keycloak.Users.SendInvitationAsync(Guid.Parse(UserId), TestContext.Current.CancellationToken);

    private static void AssertFailure(Exception exception, HttpStatusCode? status)
    {
        if (status is null)
        {
            Assert.IsType<TaskCanceledException>(exception);
        }
        else
        {
            Assert.Equal(status, Assert.IsType<HttpRequestException>(exception).StatusCode);
        }

        Assert.DoesNotContain(Hidden, exception.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("acme.test", exception.ToString(), StringComparison.Ordinal);
    }

    /// <summary>Without a status: a timeout.</summary>
    private sealed record Answer(HttpStatusCode? Status, string Body = "", string? Location = null);

    private sealed class Script : HttpMessageHandler, ILogger<KeycloakTenantUsers>
    {
        private readonly Queue<Answer> _answers;

        public Script(params Answer[] answers)
        {
            _answers = new Queue<Answer>(answers);
            Users = new KeycloakTenantUsers(
                new HttpClient(this) { BaseAddress = new Uri(Base) },
                Options.Create(new PlatformIdentityOptions
                {
                    InvitationClientId = "the app",
                    InvitationRedirectUri = "https://app.test/?a=1&b",
                    InvitationLifetime = TimeSpan.FromMinutes(90),
                }),
                this);
        }

        public KeycloakTenantUsers Users { get; }

        /// <summary>Method and URI relative to the realm.</summary>
        public List<string> Calls { get; } = [];

        public List<string> Bodies { get; } = [];

        public List<(LogLevel Level, string Message)> Logged { get; } = [];

        /// <summary>The request of the caller, cancelled while the join is in progress.</summary>
        public CancellationTokenSource? AbortedAtJoin { get; init; }

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter) => Logged.Add((logLevel, formatter(state, exception)));

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls.Add($"{request.Method} {request.RequestUri!.AbsoluteUri[Base.Length..]}");
            Bodies.Add(request.Content is null ? "" : await request.Content.ReadAsStringAsync(cancellationToken));

            if (AbortedAtJoin is not null && Calls[^1] == Join)
            {
                await AbortedAtJoin.CancelAsync();
            }

            cancellationToken.ThrowIfCancellationRequested();

            var answer = _answers.Dequeue();
            var status = answer.Status ?? throw new TaskCanceledException("timeout", new TimeoutException());
            var response = new HttpResponseMessage(status)
            {
                Content = new StringContent(answer.Body, Encoding.UTF8, "application/json"),
            };
            if (answer.Location is not null)
            {
                response.Headers.Location = new Uri(answer.Location);
            }

            return response;
        }
    }
}
