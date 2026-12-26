using System.Runtime.CompilerServices;
using System.Text;

namespace DataRelay.WebStudio.Audit;

// The lines of a file read from a byte backwards, a block at a time, so a
// page of the log costs what it holds rather than everything newer than it.
// Each block comes back as the lines that start in it, newest first, each
// with the byte it starts at; a line longer than a block is read on until its
// start and comes back whole. A last line with no newline, torn or caught
// halfway, comes back like any other: opening it is what fails.
public static class AuditLinesBack
{
    public const int BlockSize = 64 * 1024;

    public static async IAsyncEnumerable<IReadOnlyList<(long Start, string Line)>> ReadAsync(Stream stream, long end, [EnumeratorCancellation] CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(stream);

        long position = Math.Min(end, stream.Length);

        // The end of a line whose start is not read yet, in the pieces it was
        // read in, the last first: joined once, when the start is found, so a
        // long line costs its length and not the square of it.
        List<byte[]> pending = [];
        while (position > 0)
        {
            int size = (int)Math.Min(BlockSize, position);
            position -= size;
            byte[] read = new byte[size];
            stream.Position = position;
            await stream.ReadExactlyAsync(read, ct);

            List<(long Start, string Line)> lines = [];
            int lineEnd = size;
            for (int at = size - 1; at >= 0; at--)
            {
                if (read[at] != '\n')
                {
                    continue;
                }

                // A newline as the last byte ends the line handed out before,
                // or the file: no line starts after it.
                if (at + 1 < size || pending.Count > 0)
                {
                    lines.Add((position + at + 1, Joined(read.AsSpan(at + 1, lineEnd - at - 1), pending)));
                }

                lineEnd = at;
            }

            if (position == 0 && lineEnd > 0)
            {
                lines.Add((0, Joined(read.AsSpan(0, lineEnd), pending)));
            }

            pending.Add(lineEnd == size ? read : read[..lineEnd]);
            if (lines.Count > 0)
            {
                yield return lines;
            }
        }
    }

    // The start of a line and the pieces of its end, which it takes.
    private static string Joined(ReadOnlySpan<byte> start, List<byte[]> pending)
    {
        if (pending.Count == 0)
        {
            return Encoding.UTF8.GetString(start);
        }

        byte[] line = new byte[start.Length + pending.Sum(piece => piece.Length)];
        start.CopyTo(line);
        int at = start.Length;
        foreach (byte[] piece in Enumerable.Reverse(pending))
        {
            piece.CopyTo(line, at);
            at += piece.Length;
        }

        pending.Clear();
        return Encoding.UTF8.GetString(line);
    }
}
