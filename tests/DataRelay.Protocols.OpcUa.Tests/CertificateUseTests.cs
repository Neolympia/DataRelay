using Xunit;

namespace DataRelay.Protocols.OpcUa.Tests;

// Which station presented which PLC certificate, and which sessions are open
// with each: what tells an operator which PLC a certificate belongs to, and
// what taking trust away has to end.
public sealed class CertificateUseTests
{
    // A station is listed under the last certificate it presented only, so a
    // PLC replaced by another does not leave its station's name on the old
    // certificate; stations sharing a certificate are all listed, in name
    // order. Thumbprints match whatever their case.
    [Fact]
    public void StationsOf_NamesTheStationsWhoseLatestCertificateItIs()
    {
        var use = new CertificateUse();
        use.Presented("Line2", "AA");
        use.Presented("Line1", "AA");
        use.Presented("Line3", "AA");
        use.Presented("Line3", "BB");

        Assert.Equal(["Line1", "Line2"], use.StationsOf("aa"));
        Assert.Equal(["Line3"], use.StationsOf("BB"));
        Assert.Empty(use.StationsOf("CC"));
    }

    // Withdrawing a certificate ends each open session made with it, counts
    // them, and leaves the sessions of other certificates and the ones already
    // ended alone, so a station whose link dropped is not counted or touched
    // twice.
    [Fact]
    public void Withdraw_EndsTheOpenSessionsOfThatCertificateOnly()
    {
        var use = new CertificateUse();
        int ended = 0;
        var open = new TaskCompletionSource();
        var gone = new TaskCompletionSource();
        var other = new TaskCompletionSource();
        use.Opened("AA", open.Task, () => { ended++; open.TrySetResult(); });
        use.Opened("AA", gone.Task, () => ended += 100);
        use.Opened("BB", other.Task, () => ended += 1000);
        gone.SetResult();

        Assert.Equal(1, use.Withdraw("aa"));
        Assert.Equal(1, ended);
        Assert.Equal(0, use.Withdraw("AA"));
    }
}
