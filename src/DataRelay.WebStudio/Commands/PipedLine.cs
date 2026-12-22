namespace DataRelay.WebStudio.Commands;

// A line piped into a command, as it was meant. Windows PowerShell 5.1 on a
// console whose code page is UTF-8 (65001) starts what it pipes to a program
// with a byte order mark, whatever $OutputEncoding says; kept, it would be
// the first character of a password or a connection string.
public static class PipedLine
{
    internal const char ByteOrderMark = '\uFEFF';

    public static string? Read(TextReader input)
    {
        ArgumentNullException.ThrowIfNull(input);
        string? line = input.ReadLine();
        return line is [ByteOrderMark, ..] ? line[1..] : line;
    }
}
