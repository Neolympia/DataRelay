using DataRelay.Engine.Pieces;

namespace DataRelay.Testing;

// The pieces of the tests that are not about one kind of PLC or database:
// the controller named Test, the protocol and the provider named "test",
// each reading its section of that name. A station of these is written as
// no real piece would accept, so a test that passes on it shows the engine
// and the studio asked the pieces they were handed.
public static class TestCatalog
{
    // The controller's.
    public const string Name = "Test";

    // The protocol's and the provider's, the key of their sections.
    public const string Section = "test";

    public static PieceCatalog Instance { get; } = With();

    // The protocol and the provider of Instance, for a station made without
    // a file.
    public static IPlcProtocol Protocol => Instance.Protocols[0];

    public static IDatabaseProvider Provider => Instance.Providers[0];

    // The protocol at work made for the protocol, or one whose PLCs are
    // switched off; the signatures given, or none to ask; the executors
    // given, or a database no station reaches; the probes given, or none; the
    // protocol's fields given, or none; the databases' answers given, or all online.
    public static PieceCatalog With(
        Func<IPlcProtocol, IRunningProtocol>? running = null,
        IProcedureSignatureReader? signatures = null,
        IProcedureExecutorFactory? executors = null,
        IReadOnlyList<IDeviceProbe>? probes = null,
        IReadOnlyList<SectionField>? fields = null,
        IConnectionCheck? check = null) =>
        new(
            [TestController.Instance],
            [new TestProtocol(Section, protocol => new TestPreparedProtocol(running?.Invoke(protocol) ?? new TestRunningProtocol(protocol, new UnreachablePlc())), fields: fields)],
            [new TestBridge(Section, TestController.Instance.Name)],
            [new TestDatabaseProvider(Section, executors ?? new NoDatabase(), new TestConnectionFormat(), signatures, check)],
            probes ?? [],
            []);
}
