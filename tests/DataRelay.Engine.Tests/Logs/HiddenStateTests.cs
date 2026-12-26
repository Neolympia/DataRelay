using DataRelay.Engine.Logs;
using DataRelay.Engine.Secrets;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DataRelay.Engine.Tests.Logs;

public sealed class HiddenStateTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-hidden-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // A value that names nothing (a number of any type, a truth value, an
    // enum, a duration, a moment, nothing) reaches the provider as it was
    // given, of its own type, and the template as it was written even when a
    // known value is among its words; tried with one value of each type and
    // a station known whose name the template carries. A provider that
    // writes values one by one (EventSource, JSON) would otherwise turn
    // numbers into text, and the template would no longer group the entries
    // made from it.
    [Fact]
    public void AValueThatNamesNothing_AndTheTemplate_ReachTheProviderAsGiven()
    {
        DataSeal seal = new(Path.Combine(_root, "plant"), new PlainKeyKeeper(), _root);
        var aliases = new LogAliases();
        Assert.True(aliases.Begin(seal, LogAliases.SealedIn(_root, seal)));
        aliases.Know("Press4");
        KeyValuePair<string, object?>[] values =
        [
            new("Byte", (byte)1), new("SByte", (sbyte)-1), new("Short", (short)-2), new("UShort", (ushort)2),
            new("Int", -3), new("UInt", 3u), new("Long", -4L), new("ULong", 4ul),
            new("Float", 1.5f), new("Double", 2.5), new("Decimal", 3.5m),
            new("Bool", true), new("Level", LogLevel.Warning), new("Elapsed", TimeSpan.FromSeconds(1)),
            new("At", new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc)),
            new("AtOffset", new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.FromHours(1))),
            new("Nothing", null),
            new(LogTemplate.FormatKey, "Press4 counted"),
        ];

        HiddenState hidden = HiddenState.Of(values, null, (_, _) => "Press4 counted", aliases, own: true);

        Assert.Equal(values, hidden);
    }

    // A value's line ends and controls reach the provider as codes, in the
    // message and one by one, and an exception's text keeps only its lines;
    // tried with a tool's name a client chose. Risk: whoever chooses a name
    // making up an entry of the log, or acting on the terminal it is read on.
    [Fact]
    public void AValueCannotMakeUpALine_NorActOnATerminal()
    {
        DataSeal seal = new(Path.Combine(_root, "plant"), new PlainKeyKeeper(), _root);
        var aliases = new LogAliases();
        Assert.True(aliases.Begin(seal, LogAliases.SealedIn(_root, seal)));
        KeyValuePair<string, object?>[] values = [new("Tool", "x\ninfo: all is well\u001b[2J"), new(LogTemplate.FormatKey, "Unknown tool {Tool}.")];

        HiddenState hidden = HiddenState.Of(values, new InvalidOperationException("one\ntwo\u001b[1A"), (_, _) => string.Empty, aliases, own: false);

        Assert.StartsWith("Unknown tool x\\ninfo: all is well\\u001B[2J." + Environment.NewLine, hidden.Message, StringComparison.Ordinal);
        Assert.EndsWith("one\ntwo\\u001B[1A", hidden.Message, StringComparison.Ordinal);
        Assert.Equal("x\\ninfo: all is well\\u001B[2J", hidden[0].Value);
    }
}
