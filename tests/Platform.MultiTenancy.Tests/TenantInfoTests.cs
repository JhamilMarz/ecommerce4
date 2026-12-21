namespace Platform.MultiTenancy.Tests;

public sealed class TenantInfoTests
{
    private static readonly Guid _id = Guid.NewGuid();

    [Theory]
    [InlineData("abc")]
    [InlineData("tenant_1")]
    [InlineData("a23456789012345678901234567890")]
    public void Constructor_ValidKey_BuildsSchema(string key)
    {
        var tenant = new TenantInfo(_id, key);

        Assert.Equal(_id, tenant.Id);
        Assert.Equal(key, tenant.Key);
        Assert.Equal("t_" + key, tenant.Schema);
    }

    [Theory]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("a234567890123456789012345678901")]
    [InlineData("Acme")]
    [InlineData("acme-corp")]
    [InlineData("acme\"; drop schema public; --")]
    [InlineData("acme\n")]
    public void Constructor_InvalidKey_Throws(string key)
    {
        var exception = Assert.Throws<ArgumentException>(() => new TenantInfo(_id, key));

        Assert.Equal("key", exception.ParamName);
    }

    [Fact]
    public void Constructor_NullKey_Throws() =>
        Assert.Throws<ArgumentException>(() => new TenantInfo(_id, null!));

    [Fact]
    public void Constructor_EmptyId_Throws()
    {
        var exception = Assert.Throws<ArgumentException>(() => new TenantInfo(Guid.Empty, "acme"));

        Assert.Equal("id", exception.ParamName);
    }

    [Fact]
    public void Equality_SameIdAndKey_Equal() =>
        Assert.Equal(new TenantInfo(_id, "acme"), new TenantInfo(_id, "acme"));

    [Fact]
    public void QuoteIdentifier_DoublesQuotes() =>
        Assert.Equal("\"a\"\"b\"", TenantSearchPathInterceptor.QuoteIdentifier("a\"b"));
}
