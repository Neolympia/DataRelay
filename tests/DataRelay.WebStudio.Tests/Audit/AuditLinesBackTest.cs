using System.Text;
using DataRelay.WebStudio.Audit;
using Xunit;

namespace DataRelay.WebStudio.Tests.Audit;

public sealed class AuditLinesBackTest
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The lines before a byte come back newest first, each with the byte it
    // starts at, a blank one kept blank and a last one without its newline
    // kept as it is; the newline ending the file starts no line. Risk: a
    // page that loses or repeats an entry, or a next pointing into the
    // middle of a line.
    [Fact]
    public async Task Lines_ComeBackNewestFirst_WithWhereEachStarts()
    {
        byte[] content = Encoding.UTF8.GetBytes("one\ntwo\n\nthree\nfour");

        Assert.Equal([(15L, "four"), (9L, "three"), (8L, ""), (4L, "two"), (0L, "one")], await ReadAsync(content, long.MaxValue));
        Assert.Equal([(4L, "two"), (0L, "one")], await ReadAsync(content, 8));
        Assert.Equal([(0L, "one")], await ReadAsync(Encoding.UTF8.GetBytes("one\n"), long.MaxValue));
        Assert.Empty(await ReadAsync(content, 0));
    }

    // The newest line of a long file is had by reading its last block alone,
    // and a line longer than a block comes back whole. Risk: a page of the
    // log that reads every month whole, its cost growing with the log rather
    // than with the page.
    [Fact]
    public async Task TheNewestLine_ReadsTheLastBlockAlone_AndALongLineComesBackWhole()
    {
        string line = new('x', 999);
        string longLine = new('y', AuditLinesBack.BlockSize * 2);
        byte[] content = Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat(line + "\n", 1000)) + longLine + "\n");
        using var stream = new LowestReadStream(content);

        await using IAsyncEnumerator<IReadOnlyList<(long Start, string Line)>> blocks = AuditLinesBack.ReadAsync(stream, long.MaxValue, Ct).GetAsyncEnumerator(Ct);
        Assert.True(await blocks.MoveNextAsync());

        Assert.Equal((1000L * 1000, longLine), blocks.Current[0]);
        Assert.True(stream.LowestRead >= content.Length - longLine.Length - (2 * AuditLinesBack.BlockSize));
    }

    // A line costs what it holds, however many blocks it spans: what is
    // allocated to read it stays within a few times its length. Risk: one very
    // long entry making every reading of the log's page copy it again and
    // again, for minutes.
    [Fact]
    public async Task ALongLine_IsNotCopiedAgainAtEveryBlock()
    {
        byte[] content = [.. Enumerable.Repeat((byte)'x', 200 * AuditLinesBack.BlockSize), (byte)'\n'];

        long before = GC.GetAllocatedBytesForCurrentThread();
        List<(long Start, string Line)> lines = await ReadAsync(content, content.Length);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(content.Length - 1, Assert.Single(lines).Line.Length);
        Assert.InRange(allocated, 1, 10L * content.Length);
    }

    private static async Task<List<(long Start, string Line)>> ReadAsync(byte[] content, long end)
    {
        using var stream = new MemoryStream(content);
        List<(long Start, string Line)> lines = [];
        await foreach (IReadOnlyList<(long Start, string Line)> block in AuditLinesBack.ReadAsync(stream, end, Ct))
        {
            lines.AddRange(block);
        }

        return lines;
    }
}
