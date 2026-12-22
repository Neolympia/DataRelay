using System.CommandLine;
using System.Diagnostics.CodeAnalysis;

namespace DataRelay.WebStudio.Commands;

// A command of the terminal and the studio's routes it does the work of, as
// the route table writes them (for example "GET /api/state"): a test pairs
// every route with a command, or with the reason it has none, so the terminal
// cannot quietly fall behind the page.
[SuppressMessage("Design", "CA1010", Justification = "A command is enumerable for System.CommandLine's collection initializers alone.")]
public sealed class RouteCommand : Command
{
    public RouteCommand(string name, string description, params string[] mirrors)
        : base(name, description)
    {
        ArgumentNullException.ThrowIfNull(mirrors);
        Mirrors = mirrors;
    }

    public IReadOnlyList<string> Mirrors { get; }
}
