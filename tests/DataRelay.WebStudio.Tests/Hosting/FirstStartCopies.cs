using System.Net;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// A key copy and a snapshot of an installation, taken by its first
// administrator as the computer being replaced would give them, and the body
// that asks a first start to restore them.
internal static class FirstStartCopies
{
    public const string CopyPassword = "Forno linea 3: pressa ferma!";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<(byte[] Copy, byte[] Snapshot)> OfAsync(StudioHost source, string? snapshotPassword = null)
    {
        HttpClient admin = source.Users.IsEmpty ? await source.AdminAsync() : throw new InvalidOperationException("Taken once per installation.");
        HttpResponseMessage copy = await StudioHost.PostAsync(admin, "/api/key-copy/export", new { password = CopyPassword, ownPassword = StudioHost.AdminPassword });
        HttpResponseMessage snapshot = await StudioHost.PostAsync(admin, "/api/snapshot/export", new { password = snapshotPassword });
        Assert.Equal(HttpStatusCode.OK, copy.StatusCode);
        Assert.Equal(HttpStatusCode.OK, snapshot.StatusCode);
        return (await copy.Content.ReadAsByteArrayAsync(Ct), await snapshot.Content.ReadAsByteArrayAsync(Ct));
    }

    public static object Body(byte[] copy, string? copyPassword, byte[] snapshot, string? snapshotPassword) => new
    {
        keyCopy = Convert.ToBase64String(copy),
        keyCopyPassword = copyPassword,
        snapshot = Convert.ToBase64String(snapshot),
        snapshotPassword,
    };
}
