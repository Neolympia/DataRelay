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

        // The bytes from position up to the start of the oldest line handed
        // out: the end of a line whose start is not read yet.
        byte[] pending = [];
        while (position > 0)
        {
            int size = (int)Math.Min(BlockSize, position);
            position -= size;
            byte[] read = new byte[size + pending.Length];
            stream.Position = position;
            await stream.ReadExactlyAsync(read.AsMemory(0, size), ct);
            pending.CopyTo(read, size);

            List<(long Start, string Line)> lines = [];
            int lineEnd = read.Length;
            for (int at = read.Length - 1; at >= 0; at--)
            {
                if (read[at] != '\n')
                {
                    continue;
                }

                // A newline as the last byte ends the line handed out before,
                // or the file: no line starts after it.
                if (at + 1 < read.Length)
                {
                    lines.Add((position + at + 1, Encoding.UTF8.GetString(read, at + 1, lineEnd - at - 1)));
                }

                lineEnd = at;
            }

            if (position == 0 && lineEnd > 0)
            {
                lines.Add((0, Encoding.UTF8.GetString(read, 0, lineEnd)));
            }

            int oldestStart = lines.Count > 0 ? (int)(lines[^1].Start - position) : read.Length;
            pending = read[..oldestStart];
            if (lines.Count > 0)
            {
                yield return lines;
            }
        }
    }
}
