using DataRelay.WebStudio.Audit;
using Xunit;

namespace DataRelay.WebStudio.Tests.Audit;

public sealed class AuditCursorTest
{
    // A cursor reads back as it was written, and only a name, a colon and
    // an offset that is not negative reads as one. Risk: a page handed a
    // next it cannot use, or a value made by hand taken as a place in the log.
    [Theory]
    [InlineData("audit-2026-09.sealed:0", true)]
    [InlineData("audit-2026-09.sealed:123456", true)]
    [InlineData("42", false)]
    [InlineData(":12", false)]
    [InlineData("audit-2026-09.sealed:", false)]
    [InlineData("audit-2026-09.sealed:-1", false)]
    [InlineData("audit-2026-09.sealed:1e3", false)]
    [InlineData(null, false)]
    public void ACursor_ReadsBackAsItWasWritten(string? text, bool valid)
    {
        Assert.Equal(valid, AuditCursor.TryParse(text, out AuditCursor? cursor));
        Assert.Equal(valid ? text : null, cursor?.ToString());
    }

    // The page after a cursor reads every file sorting before its own, its
    // own up to the offset, and nothing of a newer one; a name that is none
    // of the log's files only sorts among them. Risk: entries shown twice,
    // left out, or a file opened because a cursor named it.
    [Fact]
    public void ACursor_ReadsOlderFilesWhole_ItsOwnUpToItsOffset_AndNoNewer()
    {
        var cursor = new AuditCursor("audit-2026-09.sealed", 300);

        Assert.Equal(long.MaxValue, cursor.EndIn("audit-2026-08.sealed"));
        Assert.Equal(300, cursor.EndIn("audit-2026-09.sealed"));
        Assert.Null(cursor.EndIn("audit-2026-10.sealed"));
        Assert.Null(new AuditCursor("../secret", 0).EndIn("audit-2026-09.sealed"));
    }
}
