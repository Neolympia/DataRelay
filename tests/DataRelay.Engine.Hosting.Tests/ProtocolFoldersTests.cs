using Xunit;

namespace DataRelay.Engine.Hosting.Tests;

public sealed class ProtocolFoldersTests
{
    // A file under the protocols' root is kept in a copy of the installation
    // only when the protocol whose folder it is in says so, by its path in
    // that folder: tried with the test protocol, which keeps what is in
    // kept/, with a file it keeps and one it does not, one in the folder of
    // no protocol, one with the protocol's name differently cased, and one
    // straight under the root. Risk: a snapshot carrying a file no protocol
    // owns, or asking one protocol about another's files.
    [Fact]
    public void AProtocolsFile_IsKeptOnlyWhenItsProtocolSaysSo()
    {
        Assert.True(ProtocolFolders.IsKept(TestCatalog.Instance, "test/kept/a.der"));
        Assert.False(ProtocolFolders.IsKept(TestCatalog.Instance, "test/other/a.der"));
        Assert.False(ProtocolFolders.IsKept(TestCatalog.Instance, "nobody/kept/a.der"));
        Assert.False(ProtocolFolders.IsKept(TestCatalog.Instance, "TEST/kept/a.der"));
        Assert.False(ProtocolFolders.IsKept(TestCatalog.Instance, "kept"));
    }
}
