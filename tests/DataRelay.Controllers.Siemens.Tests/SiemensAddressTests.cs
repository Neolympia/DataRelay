using Xunit;

namespace DataRelay.Controllers.Siemens.Tests;

public sealed class SiemensAddressTests
{
    // A tag has one spelling as the engine carries it: its names joined by
    // dots, bare when a name is an identifier and in quotes otherwise, whether
    // the station wrote it that way, as TIA Portal shows it or with every name
    // in quotes as the server does. Risk: one tag under two spellings, seen as
    // two tags, or a tag pasted from TIA Portal refused.
    [Theory]
    [InlineData("Tag", "Tag")]
    [InlineData("\"Tag\"", "Tag")]
    [InlineData("DB.Member", "DB.Member")]
    [InlineData("\"DB\".Member", "DB.Member")]
    [InlineData("\"DB\".\"Member\"", "DB.Member")]
    [InlineData("\"Types\".\"Lines\"[2].\"Speed\"", "Types.Lines[2].Speed")]
    [InlineData("Grid[1,1]", "Grid[1,1]")]
    [InlineData("_Dati.Peso_2", "_Dati.Peso_2")]
    [InlineData("Größe.Wert", "Größe.Wert")]
    [InlineData("\"Name with spaces\".\"a.b\"", "\"Name with spaces\".\"a.b\"")]
    [InlineData("DB.\"1st\"", "DB.\"1st\"")]
    public void Canonical_ATag_IsItsOneSpelling(string text, string canonical)
    {
        Assert.Equal(canonical, SiemensAddress.Canonical(text));
    }

    // Anything else is not a tag of a Siemens PLC: a prefix written by hand, a
    // node of the standard address space, a name that is not an identifier
    // without its quotes, quotes left open, an empty name, or text around the
    // address. Risk: an address the engine would complete into a node that does
    // not exist, found only when the line runs.
    [Theory]
    [InlineData("ns=3;s=\"DB\".\"Member\"")]
    [InlineData("nsu=http://www.siemens.com/simatic-s7-opcua;s=\"DB\"")]
    [InlineData("s=Foo")]
    [InlineData("i=85")]
    [InlineData("1st.Member")]
    [InlineData("DB.With Space")]
    [InlineData("DB..Member")]
    [InlineData("DB.")]
    [InlineData(".DB")]
    [InlineData("\"DB")]
    [InlineData("\"\"")]
    [InlineData("\"DB\"Member")]
    [InlineData("\"DB\"[x]")]
    [InlineData("[1]")]
    [InlineData("\"DB\"\n")]
    [InlineData(" \"DB\"")]
    public void Canonical_AnythingElse_IsNothing(string text)
    {
        Assert.Null(SiemensAddress.Canonical(text));
    }

    // The S7-1500's server names a node with every name of its address in
    // quotes, indexes as they are. Risk: a tag sent to the PLC under a name
    // its server does not have.
    [Theory]
    [InlineData("Tag", "\"Tag\"")]
    [InlineData("Types.Lines[2].Speed", "\"Types\".\"Lines\"[2].\"Speed\"")]
    [InlineData("\"My DB\".\"a.b\"[1,1]", "\"My DB\".\"a.b\"[1,1]")]
    public void NodeName_QuotesEveryName(string address, string node)
    {
        Assert.Equal(node, SiemensAddress.NodeName(address));
    }

    // Only a name in the server's form, every name in quotes, is the node of a
    // tag, and it comes back in a station's spelling; a node of the server's
    // own tree, named without quotes, is none. Risk: browsing the PLC fills a
    // tag with an address the station then refuses, or with one of the
    // server's folders.
    [Theory]
    [InlineData("\"DB\".\"Member\"", "DB.Member")]
    [InlineData("\"My DB\".\"Lines\"[2]", "\"My DB\".Lines[2]")]
    [InlineData("DataBlocksGlobal", null)]
    [InlineData("\"DB\".Member", null)]
    public void OfNodeName_OnlyTheServersForm_IsAnAddress(string name, string? address)
    {
        Assert.Equal(address, SiemensAddress.OfNodeName(name));
    }
}
