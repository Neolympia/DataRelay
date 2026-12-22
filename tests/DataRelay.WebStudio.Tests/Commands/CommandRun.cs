using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Commands;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Hosting;
using DataRelay.WebStudio.Tests.Hosting;
using Xunit;

namespace DataRelay.WebStudio.Tests.Commands;

// A terminal's command run as the program runs it, read from a command line
// and sent over a channel, with what it wrote, what it asked and its exit code.
internal static class CommandRun
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static Task<Run> RunAsync(StudioHost host, string[] args, params string[] answers) =>
        RunAsync(host.Channel.Address, args, answers);

    // A command that reads its input as well, given whole.
    public static Task<Run> RunWithInputAsync(StudioHost host, string input, string[] args, params string[] answers)
    {
        var given = new Queue<string>(answers);
        return RunAsync(host.Channel.Address, args, _ => given.TryDequeue(out string? answer) ? new Secret(answer) : null, Ct, input);
    }

    // Every answer is given as a secret, in order; Asked counts the
    // questions.
    public static Task<Run> RunAsync(ChannelAddress address, string[] args, params string[] answers)
    {
        var given = new Queue<string>(answers);
        return RunAsync(address, args, _ => given.TryDequeue(out string? answer) ? new Secret(answer) : null, Ct);
    }

    // screen: what is written shows on a terminal's screen, not in a file or a pipe.
    public static async Task<Run> RunAsync(ChannelAddress address, string[] args, Func<string, Secret?> answer, CancellationToken cancel, string input = "", bool screen = false)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        int asked = 0;
        Secret? Ask(string question)
        {
            asked++;
            return answer(question);
        }

        using var reader = new StringReader(input);
        var terminal = new Terminal(reader, output, error, Ask, screen);
        CommandLine.Reading reading = CommandLine.Read(args, ClientCommands.All(address, terminal));
        Assert.Null(reading.Start);
        int exit = await CommandLine.InvokeAsync(reading, output, error, cancel);
        return new Run(exit, output.ToString(), error.ToString(), asked);
    }

    public sealed record Run(int Exit, string Out, string Error, int Asked);
}
