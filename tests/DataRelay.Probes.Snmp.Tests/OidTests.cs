using Xunit;

namespace DataRelay.Probes.Snmp.Tests;

public sealed class OidTests
{
    // Two identifiers are equal when all their arcs are, and then have the
    // same hash; one that differs in an arc, one that is a prefix of the
    // other and null are not equal to it. Risk: two rows of a table taken for
    // one, or one row never found again by the index that names it.
    [Fact]
    public void TwoIdentifiers_AreEqualOnlyWhenAllTheirArcsAre()
    {
        Oid oid = Oid.Parse("1.3.6.1");

        Assert.Equal(oid, Oid.Parse("1.3.6.1"));
        Assert.Equal(oid.GetHashCode(), Oid.Parse("1.3.6.1").GetHashCode());
        Assert.True(oid.Equals((object)Oid.Parse("1.3.6.1")));
        Assert.NotEqual(oid, Oid.Parse("1.3.6.2"));
        Assert.NotEqual(oid, Oid.Parse("1.3.6.1.1"));
        Assert.False(oid.Equals(null));
        Assert.False(oid.Equals((object?)null));
        Assert.False(oid.Equals((object)"1.3.6.1"));
    }
}
