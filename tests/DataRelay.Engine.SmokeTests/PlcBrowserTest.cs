using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs.Reading;
using DataRelay.Protocols.OpcUa;
using DataRelay.Protocols.OpcUa.Siemens;
using Opc.Ua;
using Xunit;

namespace DataRelay.Engine.SmokeTests;

// Browsing the bench PLC's tree as the editor will: its global data blocks,
// and the members of "Types", which holds one of every type DataRelay knows,
// the UDT "Recipe" (Speed : Real, Label : String[20]), a nested structure
// and two arrays.
public sealed class PlcBrowserTest(S7PlcFixture plc) : IClassFixture<S7PlcFixture>
{
    private const string Types = "Types";

    private PlcLink Link(string? endpoint = null) =>
        new("Bench", SiemensController.Instance, EngineSetup.Catalog.Protocols[0], new OpcUaConnection(new Uri(endpoint ?? plc.EndpointUrl), OpcUaSecurityPolicy.Basic256Sha256));

    private async Task<PlcChildren> ChildrenAsync(string? node, CancellationToken ct)
    {
        var browser = new OpcUaPlcBrowser(new BrowseCalls(await plc.CreateTrustingClientAsync(ct)), S7PlcFixture.Dialects);
        PlcBrowse browse = await browser.ChildrenAsync(Link(), node, ProgramParser.MaxTags, ct);
        return Assert.IsType<PlcChildren>(browse);
    }

    // The top of the tree is every global data block, each a container of
    // tags, and only those: the server lists them in pieces, so a
    // continuation point not followed would lose blocks, and its own
    // variables (the folder's icon) are no block.
    [Fact]
    public async Task Children_OfThePlcAreItsGlobalDataBlocks()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;

        PlcChildren root = await ChildrenAsync(null, ct);

        Assert.False(root.Truncated);
        Assert.Equal(["Arrays", "Batch", "Echo", "Types"], root.Nodes.Select(node => node.Name).Order());
        Assert.All(root.Nodes, node => Assert.Equal(PlcNodeKind.Container, node.Kind));
        Assert.Contains(root.Nodes, node => node.Address == Types);
    }

    // Every member of a data block comes with the type a transaction would
    // give it, in the order the block declares them; DT and DTL are single
    // values, structures and arrays open, and an array of a known type is
    // also a tag of that type and its elements. A STRING or WSTRING declared directly in a data
    // block has no length, since the server does not say it, rather than a
    // guessed one.
    [Fact]
    public async Task Children_OfADataBlockAreItsMembersWithTheirTypes()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;

        PlcChildren members = await ChildrenAsync(Types, ct);

        PlcNode[] expected =
        [
            Value("ABool", SiemensTypes.Bool),
            Value("AByte", SiemensTypes.Byte),
            Value("AWord", SiemensTypes.Word),
            Value("ADWord", SiemensTypes.DWord),
            Value("ALWord", SiemensTypes.LWord),
            Value("ASInt", SiemensTypes.SInt),
            Value("AUSInt", SiemensTypes.USInt),
            Value("AInt", SiemensTypes.Int),
            Value("AUInt", SiemensTypes.UInt),
            Value("ADInt", SiemensTypes.DInt),
            Value("AUDInt", SiemensTypes.UDInt),
            Value("ALInt", SiemensTypes.LInt),
            Value("AULInt", SiemensTypes.ULInt),
            Value("AReal", SiemensTypes.Real),
            Value("ALReal", SiemensTypes.LReal),
            Value("AChar", SiemensTypes.Char),
            Value("AWChar", SiemensTypes.WChar),
            Value("AString", SiemensTypes.String),
            Value("AWString", SiemensTypes.WString),
            Value("ADate", SiemensTypes.Date),
            Value("ATimeOfDay", SiemensTypes.TimeOfDay),
            Value("ATime", SiemensTypes.Time),
            Value("ADateAndTime", SiemensTypes.DateAndTime),
            Value("ADtl", SiemensTypes.Dtl),
            new("Bytes", Member("Bytes"), PlcNodeKind.Array, "Byte", SiemensTypes.Byte, null, 16),
            new("Ints", Member("Ints"), PlcNodeKind.Array, "Int", SiemensTypes.Int, null, 3),
            new("Recipe", Member("Recipe"), PlcNodeKind.Structure, "Recipe"),
            new("Outer", Member("Outer"), PlcNodeKind.Structure, "\"Types\".\"Outer\"")
        ];
        Assert.Equal(new PlcChildren(expected, Truncated: false), members);
    }

    // Inside a UDT or a structure, a string's length is the one its type
    // declares, and a nested structure opens in turn.
    [Fact]
    public async Task Children_OfAStructureTakeStringLengthsFromItsType()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;

        PlcChildren recipe = await ChildrenAsync(Member("Recipe"), ct);
        PlcChildren outer = await ChildrenAsync(Member("Outer"), ct);
        PlcChildren inner = await ChildrenAsync(Member("Outer") + ".Inner", ct);

        Assert.Equal(
            new PlcChildren(
                [
                    new("Speed", Member("Recipe") + ".Speed", PlcNodeKind.Value, "Real", SiemensTypes.Real),
                    new("Label", Member("Recipe") + ".Label", PlcNodeKind.Value, "String", SiemensTypes.String, 20)
                ],
                Truncated: false),
            recipe);
        Assert.Equal(["Level", "Inner"], outer.Nodes.Select(node => node.Name));
        Assert.Equal(PlcNodeKind.Structure, outer.Nodes[1].Kind);
        Assert.Equal(
            new PlcChildren([new("Flag", Member("Outer") + ".Inner.Flag", PlcNodeKind.Value, "Bool", SiemensTypes.Bool)], Truncated: false),
            inner);
    }

    // An array opens into its elements, named and addressed by the server's
    // index, which starts at 0 even where the block declares Array[1..3]: the
    // address is the one the engine will read.
    [Fact]
    public async Task Children_OfAnArrayAreItsElements()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;

        PlcChildren ints = await ChildrenAsync(Member("Ints"), ct);
        PlcChildren bytes = await ChildrenAsync(Member("Bytes"), ct);

        Assert.Equal(
            new PlcChildren(
                [.. Enumerable.Range(0, 3).Select(i => new PlcNode($"{i}", $"{Member("Ints")}[{i}]", PlcNodeKind.Value, "Int", SiemensTypes.Int))],
                Truncated: false),
            ints);
        Assert.Equal(16, bytes.Nodes.Count);
        Assert.All(bytes.Nodes, node => Assert.Equal(SiemensTypes.Byte, node.Type));
    }

    // An array of one dimension of every type DataRelay knows is a tag taken
    // whole, of its type and as many elements as the block declares, DT and
    // DTL included, which the server holds as a matrix of bytes and as an
    // array of structures; strings at the top of a block have no length, as
    // single ones. Tried with every member of "Arrays", Array[1..10] each.
    // Risk: an array the engine reads whole that the editor can only take an
    // element at a time, or with a count or type the server does not keep.
    [Fact]
    public async Task Children_ThatAreArraysOfAKnownTypeAreTagsOfTheirElements()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;

        PlcChildren arrays = await ChildrenAsync("Arrays", ct);

        PlcNode[] expected =
        [
            .. SiemensTypes.Instance.All.Select(type => new PlcNode(
                $"A{type}", BenchTags.ArraysMember(type), PlcNodeKind.Array, type.Name, type, null, BenchTags.ArraysLength))
        ];
        Assert.Equal(expected, arrays.Nodes.Where(node => node.Name != "BigBytes"));
    }

    // A node with more children than the limit gives exactly the limit and
    // says it was cut, so a huge array neither floods the editor nor passes
    // for complete. Tried with a limit of 5 on the 16 bytes.
    [Fact]
    public async Task Children_PastTheLimitAreCutAndSaidToBe()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        OpcUaClient client = await plc.CreateTrustingClientAsync(ct);

        await using BrowseSession browse = await client.OpenBrowseAsync(Link(), ct);
        PlcChildren cut = await new S7TreeLevel(browse.Session, limit: 5).ReadAsync(ExpandedNodeId.ToNodeId(SiemensNodes.Of(Member("Bytes")), browse.Session.NamespaceUris), ct);

        Assert.True(cut.Truncated);
        Assert.Equal(["0", "1", "2", "3", "4"], cut.Nodes.Select(node => node.Name));
    }

    // A level the server sends in pieces is read whole: every continuation
    // point is followed, or members past the first piece would be lost
    // without a word. Tried with pieces of 2 on the 28 members of "Types".
    [Fact]
    public async Task Children_SentInPiecesAreReadWhole()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        OpcUaClient client = await plc.CreateTrustingClientAsync(ct);

        await using BrowseSession browse = await client.OpenBrowseAsync(Link(), ct);
        PlcChildren pieces = await new S7TreeLevel(browse.Session, limit: 4096, piece: 2).ReadAsync(ExpandedNodeId.ToNodeId(SiemensNodes.Of(Types), browse.Session.NamespaceUris), ct);

        Assert.Equal(await ChildrenAsync(Types, ct), pieces);
        Assert.Equal(28, pieces.Nodes.Count);
    }

    // A node the PLC does not have, or text that is no node address, is
    // unknown, not an empty node: the editor must not show a member as
    // having no children when it is not there at all.
    [Fact]
    public async Task Children_OfANodeThatIsNotThereAreUnknown()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var browser = new OpcUaPlcBrowser(new BrowseCalls(await plc.CreateTrustingClientAsync(ct)), S7PlcFixture.Dialects);

        Assert.IsType<PlcNodeUnknown>(await browser.ChildrenAsync(Link(), Member("Nope"), ProgramParser.MaxTags, ct));
        Assert.IsType<PlcNodeUnknown>(await browser.ChildrenAsync(Link(), "not a node", ProgramParser.MaxTags, ct));
    }

    // A browse the caller stops comes out as a cancellation, never as an
    // unreachable PLC: the editor would otherwise show a PLC that answers as
    // offline only because someone closed the panel.
    [Fact]
    public async Task Children_StoppedByTheCallerComeOutAsACancellation()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var browser = new OpcUaPlcBrowser(new BrowseCalls(await plc.CreateTrustingClientAsync(ct)), S7PlcFixture.Dialects);
        using var stopped = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await stopped.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => browser.ChildrenAsync(Link(), Types, ProgramParser.MaxTags, stopped.Token));
    }

    // A PLC whose certificate nobody trusted is not browsed: the browse goes
    // through the same trust as a station, so it can never be a way around it.
    [Fact]
    public async Task Children_OfAnUntrustedPlcAreRefused()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var browser = new OpcUaPlcBrowser(new BrowseCalls(await plc.CreateClientAsync(trustServer: false, ct)), S7PlcFixture.Dialects);

        Assert.IsType<PlcUnreachable>(await browser.ChildrenAsync(Link(), null, ProgramParser.MaxTags, ct));
    }

    // Reachable means the endpoint takes a connection: the bench's does, and
    // a port nothing listens on on the same machine does not, which is said
    // at once rather than waited out.
    [Fact]
    public async Task IsReachable_SaysWhetherTheEndpointTakesAConnection()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var browser = new OpcUaPlcBrowser(new BrowseCalls(await plc.CreateTrustingClientAsync(ct)), S7PlcFixture.Dialects);
        var closed = new UriBuilder(plc.EndpointUrl) { Port = 4841 }.Uri.ToString();

        Assert.True(await browser.IsReachableAsync(Link(), ct));
        Assert.False(await browser.IsReachableAsync(Link(closed), ct));
    }

    // An address where nothing answers at all leaves the wait to the caller,
    // and the wait running out comes out as a cancellation, never as a
    // verdict the caller did not get.
    [Fact]
    public async Task IsReachable_LeavesASilentAddressToTheCallersWait()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var browser = new OpcUaPlcBrowser(new BrowseCalls(await plc.CreateTrustingClientAsync(ct)), S7PlcFixture.Dialects);
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => browser.IsReachableAsync(Link("opc.tcp://192.0.2.1:4840"), wait.Token));
    }

    // The length a STRING or WSTRING declares at the top of a data block,
    // which the server does not expose, is found from writes it refuses,
    // and the variable keeps its value, even one that fills it to the
    // declared length. Tried on String[30] holding 30 characters, WString[40]
    // holding "abc" and String[64] holding nothing. Risk: a probe that
    // lands on the variable's characters, which this PLC writes for real.
    [Theory]
    [InlineData("\"Types\".\"AString\"", "123456789012345678901234567890", 30, 9)]
    [InlineData("\"Types\".\"AWString\"", "abc", 40, 15)]
    [InlineData("\"Echo\".\"Label\"", "", 64, 9)]
    public async Task StringLength_IsTheDeclaredOneAndLeavesTheValue(string path, string value, int declared, int probes)
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        OpcUaClient client = await plc.CreateTrustingClientAsync(ct);
        var node = NodeId.Parse($"ns=3;s={path}");
        await using BrowseSession values = await client.OpenBrowseAsync(Link(), ct);
        WriteResponse set = await values.Session.WriteAsync(
            null, [new WriteValue { NodeId = node, AttributeId = Attributes.Value, Value = new DataValue(Variant.From(value)) }], ct);
        Assert.Equal(StatusCodes.Good, set.Results[0].Code);

        int sent = 0;
        PlcBrowse found = await new OpcUaLengthProbe(new BrowseCalls(client), S7PlcFixture.Dialects).StringLengthAsync(Link(), node.ToString(), () => sent++, ct);

        Assert.Equal(new PlcStringLength(declared, probes), found);
        Assert.Equal(probes, sent);
        ReadResponse after = await values.Session.ReadAsync(
            null, 0, TimestampsToReturn.Neither, [new ReadValueId { NodeId = node, AttributeId = Attributes.Value }], ct);
        Assert.Equal(Variant.From(value), after.Results[0].WrappedValue);
    }

    // Only a single STRING or WSTRING is probed: any other node is said not
    // to be one without a write sent, and a node the PLC does not have is
    // unknown. Tried with an Int, a structure and a missing member. Risk: a
    // write sent to a variable of another type.
    [Fact]
    public async Task StringLength_OfAnythingElseSendsNoWrite()
    {
        plc.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        var probe = new OpcUaLengthProbe(new BrowseCalls(await plc.CreateTrustingClientAsync(ct)), S7PlcFixture.Dialects);

        int sent = 0;

        Assert.Equal(new PlcLengthUnknown(PlcLengthFailure.NotAString, "Int", 0), await probe.StringLengthAsync(Link(), Member("AInt"), () => sent++, ct));
        Assert.Equal(PlcLengthFailure.NotAString, Assert.IsType<PlcLengthUnknown>(await probe.StringLengthAsync(Link(), Member("Recipe"), () => sent++, ct)).Failure);
        Assert.IsType<PlcNodeUnknown>(await probe.StringLengthAsync(Link(), Member("Nope"), () => sent++, ct));
        Assert.Equal(0, sent);
    }

    private static string Member(string name) => $"{Types}.{name}";

    private static PlcNode Value(string name, PlcType type) =>
        new(name, Member(name), PlcNodeKind.Value, type.ToString(), type);
}
