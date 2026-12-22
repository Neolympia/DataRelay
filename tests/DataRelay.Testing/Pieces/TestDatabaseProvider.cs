using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;
using Microsoft.Extensions.Logging;

namespace DataRelay.Testing;

// A database provider of the given name, its executors, the format of its
// connections and its signatures given, its types the test ones; executors
// or a format not given are never asked of it, and without signatures it
// offers none. Its section is named as the provider is. It
// has no text on the page, so its label is its title, which the page shows
// as it comes.
public sealed class TestDatabaseProvider(
    string name,
    IProcedureExecutorFactory? executors = null,
    IConnectionFormat? format = null,
    IProcedureSignatureReader? signatures = null,
    IConnectionCheck? check = null) : IDatabaseProvider
{
    public const string TestName = TestCatalog.Section;

    public string Name => name;

    public string Label => Title;

    public string Title => $"{char.ToUpperInvariant(name[0])}{name[1..]} database";

    public IReadOnlyList<string> Codes { get; } = [];

    public IConnectionCheck Check { get; } = check ?? new TestConnectionCheck();

    public IParameterTypes Types => TestParameterTypes.Instance;

    public IConnectionFormat Format => format ?? throw new NotSupportedException("No connection is read here.");

    public IProcedureSignatureReader? Signatures => signatures;

    public DatabaseConnection? Parse(JsonElement section, string path, List<ConfigurationError> errors) =>
        SectionReader.Read<TestDatabaseSection>(section, path, errors) is null ? null : new TestDatabaseConnection();

    public JsonElement Rewritten(JsonElement section) => SectionReader.Rewritten<TestDatabaseSection>(section);

    public JsonElement NewSection() => StationConfigJson.Section(new TestDatabaseSection());

    public IProcedureExecutorFactory ExecutorsWith(ILoggerFactory loggerFactory) =>
        executors ?? throw new NotSupportedException("No procedure is run here.");
}
