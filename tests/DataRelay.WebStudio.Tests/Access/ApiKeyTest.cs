using DataRelay.WebStudio.Access;
using Xunit;

namespace DataRelay.WebStudio.Tests.Access;

public sealed class ApiKeyTest
{
    // A key handed out once parses back into the id and secret it was made
    // from, and the stored record accepts that secret and no other. If it did
    // not, a system would hold a key that never opens the API, or any secret
    // would.
    [Fact]
    public void CreatedKey_ParsesAndMatchesItsRecord()
    {
        (string key, ApiKey record) = ApiKey.Create("MES", DateTimeOffset.UnixEpoch);

        Assert.True(ApiKey.TryParse(key, out string id, out string secret));
        Assert.Equal(record.Id, id);
        Assert.True(record.Matches(secret));
        Assert.False(record.Matches(secret + "x"));
    }

    // The record is what the file keeps, and the key is not in it. Risk: a key
    // copied from the file by whoever reads the data folder.
    [Fact]
    public void Record_DoesNotHoldTheSecret()
    {
        (string key, ApiKey record) = ApiKey.Create("MES", DateTimeOffset.UnixEpoch);
        Assert.True(ApiKey.TryParse(key, out _, out string secret));

        Assert.DoesNotContain(secret, record.ToString(), StringComparison.Ordinal);
    }

    // Text that is not shaped as an id and a secret behind the key prefix
    // (nothing, another scheme, a missing id or secret) is never read as a
    // key. Otherwise an ordinary header such as a bearer token of another
    // kind would be looked up as a service key.
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Bearer abc")]
    [InlineData("drk_")]
    [InlineData("drk_abc")]
    [InlineData("drk__secret")]
    public void AnythingElse_IsNotAKey(string? text)
    {
        Assert.False(ApiKey.TryParse(text, out _, out _));
    }
}
