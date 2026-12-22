namespace DataRelay.WebStudio.Commands;

// Why a command stops short, with the exit code that says it to a script
// (ExitCode) and the message that says it to a person; Code is the route's
// own code for a refusal (Refusal), for a command that answers one with a
// question, as the page does.
public sealed class CommandException : Exception
{
    public CommandException()
    {
    }

    public CommandException(string message)
        : base(message)
    {
    }

    public CommandException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    public CommandException(int exitCode, string message, string? code = null)
        : base(message)
    {
        ExitCode = exitCode;
        Code = code;
    }

    public int ExitCode { get; } = Common.ExitCode.Fault;

    public string? Code { get; }
}
