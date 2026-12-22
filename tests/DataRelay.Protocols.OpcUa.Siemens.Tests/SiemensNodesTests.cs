using Opc.Ua;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Siemens.Tests;

public sealed class SiemensNodesTests
{
    // A Siemens address becomes the node the server names with every name in
    // quotes, in the Siemens namespace, named by URI, since the index differs
    // from server to server. Risk: a tag sent to the PLC under a wrong name,
    // or in a namespace of another server's numbering.
    [Theory]
    [InlineData("Tag", "\"Tag\"")]
    [InlineData("Types.Lines[2].Speed", "\"Types\".\"Lines\"[2].\"Speed\"")]
    public void Of_AnAddress_IsItsNodeInTheSiemensNamespace(string address, string served)
    {
        ExpandedNodeId node = SiemensNodes.Of(address);

        Assert.True(node.TryGetValue(out string name));
        Assert.Equal(served, name);
        Assert.Equal(SiemensNodes.Namespace, node.NamespaceUri);
    }

    // A node of the Siemens namespace is given back as a station writes it,
    // whichever index the server gave the namespace; one that a station cannot
    // name stays in full: another namespace, a number, a name without quotes.
    // Risk: the PLC panel filling a tag with an address the station then refuses,
    // or hiding the namespace of a node that is not Siemens'.
    [Fact]
    public void TextOf_GivesTheShortFormOnlyToWhatAStationCanName()
    {
        var namespaces = new NamespaceTable();
        ushort other = namespaces.GetIndexOrAppend("urn:other");
        ushort siemens = namespaces.GetIndexOrAppend(SiemensNodes.Namespace);

        Assert.Equal("DB.Member", SiemensNodes.TextOf(new NodeId("\"DB\".\"Member\"", siemens), namespaces));
        Assert.Equal($"ns={other};s=\"DB\"", SiemensNodes.TextOf(new NodeId("\"DB\"", other), namespaces));
        Assert.Equal($"ns={siemens};i=7", SiemensNodes.TextOf(new NodeId(7u, siemens), namespaces));
        Assert.Equal($"ns={siemens};s=DataBlocksGlobal", SiemensNodes.TextOf(new NodeId("DataBlocksGlobal", siemens), namespaces));
    }
}
