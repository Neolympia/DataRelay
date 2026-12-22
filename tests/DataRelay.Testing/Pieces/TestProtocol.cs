using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;
using Microsoft.Extensions.Logging;

namespace DataRelay.Testing;

// A protocol as the catalog lists it, speaking to the controllers its bridges
// name. Its section, named as the protocol is, holds the host of the PLC; a
// host left out is the one error it has. A message carries at most
// MaxArrayLength elements of an array, a number of its own, so a test that
// meets it was given it by the protocol; so are its Overclock intervals
// (Intervals), the most tags a station watches (MostWatched) and the floors
// of its library's logs, none unless given. At a start it hands over what
// prepare makes of it, and refuses to prepare without one. Of its folder it
// keeps what is in kept/. A host typed bare is completed with "test://". It
// has no text on the page, so its label is its title, which the page shows
// as it comes. Its other fields are those a test gives, none by default.
public sealed class TestProtocol(
    string name,
    Func<IPlcProtocol, IPreparedProtocol>? prepare = null,
    int mostArrayElements = TestProtocol.MaxArrayLength,
    IReadOnlyList<int>? overclockIntervals = null,
    int mostWatchedTags = TestProtocol.MostWatched,
    IReadOnlyDictionary<string, LogLevel>? logFloors = null,
    IReadOnlyList<SectionField>? fields = null) : IPlcProtocol
{
    public const string HostMissing = "config.test.hostMissing";

    public const int MaxArrayLength = 1000;

    public const int MostWatched = 40;

    public static readonly IReadOnlyList<int> Intervals = [10, 20, 40];

    public string Name => name;

    public string Label => Title;

    public string Title => $"{char.ToUpperInvariant(name[0])}{name[1..]} protocol";

    public int MostArrayElements => mostArrayElements;

    public IReadOnlyList<int> OverclockIntervals => overclockIntervals ?? Intervals;

    public int MostWatchedTags => mostWatchedTags;

    public IReadOnlyDictionary<string, LogLevel> LogFloors => logFloors ?? new Dictionary<string, LogLevel>();

    public IReadOnlyList<string> Codes { get; } = [HostMissing];

    public PlcConnection? Parse(JsonElement section, string path, List<ConfigurationError> errors)
    {
        if (SectionReader.Read<TestPlcSection>(section, path, errors) is not { } read)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(read.Host))
        {
            errors.Add(new ConfigurationError(Address.PathIn(path), HostMissing, "The host is missing."));
            return null;
        }

        return new TestConnection(read.Host);
    }

    public string? AddressWritten(JsonElement section) => SectionReader.Peek<TestPlcSection>(section)?.Host;

    // What follows its scheme.
    public string? HostWritten(JsonElement section) => AddressWritten(section)?.Split("://")[^1];

    public JsonElement Rewritten(JsonElement section) => SectionReader.Rewritten<TestPlcSection>(section);

    public SectionField Address { get; } = new("host", "Host", null, [], string.Empty);

    public IReadOnlyList<SectionField> Fields => fields ?? [];

    public JsonElement NewSection(string address) => StationConfigJson.Section(new TestPlcSection(Completed(address)));

    public JsonElement Completed(JsonElement section) =>
        SectionReader.Peek<TestPlcSection>(section) is { Host: { } typed } && Completed(typed) is var held && held != typed
            ? StationConfigJson.Section(new TestPlcSection(held))
            : section;

    // A host typed bare is given the protocol's scheme, as a real protocol
    // completes what people type.
    public static string Completed(string typed) =>
        typed.Trim() is var text && (text.Length == 0 || text.Contains("://", StringComparison.Ordinal)) ? text : $"test://{text}";

    // What the last start handed it.
    public ProtocolStart? Started { get; private set; }

    public Task<IPreparedProtocol> PrepareAsync(ProtocolStart start, CancellationToken ct)
    {
        Started = start;
        return prepare is null
            ? Task.FromException<IPreparedProtocol>(new NotSupportedException("Nothing is prepared here."))
            : Task.FromResult(prepare(this));
    }

    public bool IsKept(string path) => path.StartsWith("kept/", StringComparison.Ordinal);
}
