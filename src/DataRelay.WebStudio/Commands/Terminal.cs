using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Commands;

// Where a command writes and what it asks: questions and messages on the
// error stream, so what a command writes out stays an answer a script can
// read; secrets asked without echo. Screen: what is written out shows on a
// screen, not in a file or a pipe.
public sealed record Terminal(TextReader In, TextWriter Out, TextWriter Error, Func<string, Secret?> AskSecret, bool Screen = false)
{
    public static Terminal Console { get; } = new(
        System.Console.In,
        System.Console.Out,
        System.Console.Error,
        question => HiddenLine.Read(System.Console.Error, question),
        !System.Console.IsOutputRedirected);

    public string? AskLine(string question)
    {
        Error.Write(question);
        return PipedLine.Read(In)?.Trim();
    }

    // A secret being chosen, asked twice so a slip of the finger is caught
    // before it becomes the secret.
    public Secret AskNewSecret(string question, string again)
    {
        Secret first = AskSecret(question) ?? throw new CommandException(ExitCode.Refused, "Nothing was given.");
        Secret second = AskSecret(again) ?? throw new CommandException(ExitCode.Refused, "Nothing was given the second time.");
        return first.Reveal() == second.Reveal()
            ? first
            : throw new CommandException(ExitCode.Refused, "The two differ: nothing was changed.");
    }

    // A password that has to be given: none is refused.
    public Secret AskPassword(string question) =>
        AskSecret(question) ?? throw new CommandException(ExitCode.Refused, "No password was given.");
}
