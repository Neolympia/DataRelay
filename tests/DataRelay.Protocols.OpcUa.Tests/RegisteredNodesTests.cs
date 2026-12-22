using Opc.Ua;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Tests;

public sealed class RegisteredNodesTests
{
    private const string A = "A";
    private const string B = "B";
    private const string C = "C";
    private const string D = "D";

    // A node is asked of the server once in a session, whoever asks and
    // however often: later requests carry only the nodes not asked about
    // yet, a node named twice in one list goes once, and a list with nothing
    // new sends no request. Each node then has the id the server gave for
    // it, by position. A node registered twice would count twice against the
    // maximum a PLC registers, and a request at every run would cost more
    // than registering saves. Tried with A and B, then A, B, C with C
    // repeated, then the same again.
    [Fact]
    public async Task ANode_IsRegisteredOnceInASession()
    {
        var server = new Server();
        RegisteredNodes nodes = server.Nodes();
        CancellationToken ct = TestContext.Current.CancellationToken;

        await nodes.RegisterAsync([A, B], ct);
        await nodes.RegisterAsync([A, B, C, C], ct);
        await nodes.RegisterAsync([C, A, B], ct);

        Assert.Equal([["A", "B"], ["C"]], server.Requests);
        Assert.Equal([Server.IdOf("A"), Server.IdOf("B"), Server.IdOf("C")], [IdOf(nodes, A), IdOf(nodes, B), IdOf(nodes, C)]);
    }

    // Runs of several transactions share a session and its nodes, and may
    // ask at the same moment: the nodes still reach the server once. Without
    // the turn each takes, both would find the nodes missing and register
    // them twice. Tried with twenty requests for the same three nodes
    // started together, against a server that answers after a pause.
    [Fact]
    public async Task NodesAskedForAtTheSameMoment_AreRegisteredOnce()
    {
        var server = new Server { Pause = TimeSpan.FromMilliseconds(20) };
        RegisteredNodes nodes = server.Nodes();
        CancellationToken ct = TestContext.Current.CancellationToken;

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => nodes.RegisterAsync([A, B, C], ct).AsTask(), ct)));

        Assert.Equal([["A", "B", "C"]], server.Requests);
    }

    // Nodes the server does not register, because it refuses the request or
    // answers with another number of ids than nodes, keep their names, which
    // every read and write accepts; they are not asked about again in that
    // session, the log says so once (event 2105) and they count as
    // addressed by name. Nodes registered before keep the server's ids. A
    // refusal repeated at every run would cost each run a request, and an
    // exception here would stop runs that work by name. Tried with
    // BadTooManyOperations and with one id for two nodes, after a first node
    // registered.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task NodesTheServerDoesNotRegister_KeepTheirNames_AndAreNotAskedAgain(bool refuses)
    {
        var server = new Server();
        var log = new RecordingLogger();
        RegisteredNodes nodes = server.Nodes(log);
        CancellationToken ct = TestContext.Current.CancellationToken;
        await nodes.RegisterAsync([A], ct);
        server.Refuses = refuses;
        server.AnswersShort = !refuses;

        await nodes.RegisterAsync([A, B, C], ct);
        await nodes.RegisterAsync([B, C], ct);

        Assert.Equal([["A"], ["B", "C"]], server.Requests);
        Assert.Equal([Server.IdOf("A"), Server.NameOf(B), Server.NameOf(C)], [IdOf(nodes, A), IdOf(nodes, B), IdOf(nodes, C)]);
        Assert.Single(log.Events, 2105);
        Assert.Equal(2, nodes.ByName);
    }

    // A registration the run's token cuts short, which the SDK reports as a
    // ServiceResultException (BadRequestInterrupted), ends as a cancellation:
    // the nodes keep no id, nothing counts as by name, the log warns of
    // nothing (2105, 2106), and the next request asks for them again. Taken
    // for a refusal, a first run of many tags slower than its block's
    // timeout would leave every node by name, several times slower, for the
    // whole session. Tried with A and B interrupted, then asked again.
    [Fact]
    public async Task ARegistrationCutShort_IsACancellation_AndIsAskedAgain()
    {
        using var run = new CancellationTokenSource();
        var server = new Server { Interrupts = run };
        var log = new RecordingLogger();
        RegisteredNodes nodes = server.Nodes(log);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => nodes.RegisterAsync([A, B], run.Token).AsTask());
        Assert.Null(IdOf(nodes, A));

        await nodes.RegisterAsync([A, B], TestContext.Current.CancellationToken);

        Assert.Equal([["A", "B"], ["A", "B"]], server.Requests);
        Assert.Equal([Server.IdOf("A"), Server.IdOf("B")], [IdOf(nodes, A), IdOf(nodes, B)]);
        Assert.Equal(0, nodes.ByName);
        Assert.DoesNotContain(log.Events, id => id is 2105 or 2106);
    }

    // A server past its maximum of registered nodes answers without an
    // error and hands back the names of the nodes it did not register, as an
    // S7-1500 does past the maximum set in TIA Portal: exactly those nodes
    // count as addressed by name, the call that leaves some says so, and the
    // log says so (event 2106) once per request that left any; a request that
    // left none says nothing. Risk: a station slowed down by a full server
    // with nothing on the dashboard or in the log. Tried with room for 4
    // nodes (none by name), 3 (one), 2 (both of the second request) and 0
    // (all four).
    [Theory]
    [InlineData(4, 0, 0)]
    [InlineData(3, 1, 1)]
    [InlineData(2, 2, 1)]
    [InlineData(0, 4, 2)]
    public async Task NamesHandedBack_AreCountedAsAddressedByName(int room, int byName, int warnings)
    {
        var server = new Server { Room = room };
        var log = new RecordingLogger();
        RegisteredNodes nodes = server.Nodes(log);
        CancellationToken ct = TestContext.Current.CancellationToken;

        bool first = await nodes.RegisterAsync([A, B], ct);
        bool second = await nodes.RegisterAsync([C, D], ct);
        bool third = await nodes.RegisterAsync([A, D], ct);

        Assert.Equal(byName, nodes.ByName);
        Assert.Equal([room < 2, room < 4, false], [first, second, third]);
        Assert.Equal(warnings, log.Events.Count(id => id == 2106));
        Assert.DoesNotContain(2105, log.Events);
    }

    private static NodeId? IdOf(RegisteredNodes nodes, string address) => nodes.TryGet(address, out NodeId id) ? id : null;

    // The server's side of RegisterNodes: a numeric id for every name, in
    // the order asked, and a record of what each request named.
    private sealed class Server
    {
        private readonly List<string[]> _requests = [];
        private int _registered;

        public bool Refuses { get; set; }

        public bool AnswersShort { get; set; }

        public TimeSpan Pause { get; init; }

        // The run cancelled while the next request is under way, answered as
        // the SDK answers it; once only.
        public CancellationTokenSource? Interrupts { get; set; }

        // How many nodes it registers in all; past that it hands names back.
        public int Room { get; init; } = int.MaxValue;

        public IReadOnlyList<string[]> Requests => _requests;

        public static NodeId NameOf(string address) => new(address, 3);

        public static NodeId IdOf(string name) => new((uint)(1000 + name[0]), 3);

        public RegisteredNodes Nodes(RecordingLogger? log = null) => new(NameOf, RegisterAsync, log ?? new RecordingLogger());

        private async Task<ArrayOf<NodeId>> RegisterAsync(ArrayOf<NodeId> names, CancellationToken ct)
        {
            lock (_requests)
            {
                _requests.Add([.. names.ConvertAll(name => name.IdentifierAsString)]);
            }

            await Task.Delay(Pause, ct);
            if (Interrupts is { } run)
            {
                Interrupts = null;
                await run.CancelAsync();
                throw new ServiceResultException(StatusCodes.BadRequestInterrupted);
            }

            if (Refuses)
            {
                throw new ServiceResultException(StatusCodes.BadTooManyOperations);
            }

            ArrayOf<NodeId> ids = names.ConvertAll(name => _registered++ < Room ? IdOf(name.IdentifierAsString) : name);
            return AnswersShort ? [ids[0]] : ids;
        }
    }
}
