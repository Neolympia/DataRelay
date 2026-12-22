using System.Text;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Commands;

// A secret typed at a terminal, for the commands that need one. Asked on the
// error stream, so it never mixes with what a command writes out, and read
// without echo, so it stays off the screen and its scrollback; one piped in
// is read as a line.
public static class HiddenLine
{
    public static Secret? Read(TextWriter prompt, string question)
    {
        ArgumentNullException.ThrowIfNull(prompt);
        if (Console.IsInputRedirected)
        {
            string? line = PipedLine.Read(Console.In);
            return string.IsNullOrEmpty(line) ? null : new Secret(line);
        }

        prompt.Write(question);
        var typed = new StringBuilder();
        for (ConsoleKeyInfo key = Console.ReadKey(intercept: true); key.Key != ConsoleKey.Enter; key = Console.ReadKey(intercept: true))
        {
            if (key.Key == ConsoleKey.Backspace)
            {
                typed.Length = Math.Max(0, typed.Length - 1);
            }
            else if (!char.IsControl(key.KeyChar))
            {
                typed.Append(key.KeyChar);
            }
        }

        prompt.WriteLine();
        return typed.Length == 0 ? null : new Secret(typed.ToString());
    }
}
