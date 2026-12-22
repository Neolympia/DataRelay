using System.Text;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Tests.Hosting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DataRelay.WebStudio.Tests.Access;

public sealed class SessionKeysTest
{
    // The keys that sign the session cookie are written to the data folder
    // only sealed under the data key, on every system: whoever copies the
    // folder must not be able to forge a session. Checked on the key a fresh
    // installation makes at its first sign-in: nothing else is in the
    // folder, its file opens under the data key as a key ring, and its bytes
    // hold no XML in clear.
    [Fact]
    public async Task TheSessionKeys_AreSealedUnderTheDataKey()
    {
        await using StudioHost host = await StudioHost.StartAsync();

        await host.AdminAsync();

        string file = Assert.Single(Directory.GetFiles(host.Keys));
        Assert.EndsWith(DataSeal.Extension, file, StringComparison.Ordinal);
        Assert.DoesNotContain("<key", Encoding.UTF8.GetString(await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken)), StringComparison.Ordinal);
        Assert.Contains(new SessionKeyRing(SessionKeyRing.FolderIn(host.Data, host.Seal)).GetAllElements(), key => key.Name.LocalName == "key");
    }

    // A key ring file the data key cannot open (damaged, or sealed under
    // another key) is passed over, not thrown on: the studio then makes a
    // new key and people sign in again, instead of failing every request.
    [Fact]
    public async Task AKeyThatWillNotOpen_IsPassedOver()
    {
        await using StudioHost host = await StudioHost.StartAsync();
        await host.AdminAsync();
        string file = Assert.Single(Directory.GetFiles(host.Keys));
        byte[] content = await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken);
        content[^1] ^= 1;
        await File.WriteAllBytesAsync(file, content, TestContext.Current.CancellationToken);

        Assert.Empty(new SessionKeyRing(SessionKeyRing.FolderIn(host.Data, host.Seal)).GetAllElements());
    }

    // What a session cookie was signed with at one start is read at the next:
    // a second set of services over the same folder and data key unprotects
    // what the first protected, and no new key is made. Signed out at every
    // restart, people would lose their work on the page each time the
    // service is updated.
    [Fact]
    public void ARestart_ReadsWhatTheStartBeforeSigned()
    {
        string data = Directory.CreateTempSubdirectory("datarelay-session-keys-").FullName;
        try
        {
            DataSeal seal = TestSeal.In(data);
            string signed = WithProtector(data, seal, protector => protector.Protect("mario"));
            string[] keys = Directory.GetFiles(SessionKeyRing.DirectoryIn(data));

            Assert.Equal("mario", WithProtector(data, TestSeal.In(data), protector => protector.Unprotect(signed)));
            Assert.Equal(keys, Directory.GetFiles(SessionKeyRing.DirectoryIn(data)));
        }
        finally
        {
            Directory.Delete(data, recursive: true);
        }
    }

    // One start: its own services, gone when it ends.
    private static string WithProtector(string data, DataSeal seal, Func<IDataProtector, string> use)
    {
        using ServiceProvider services = new ServiceCollection().AddSessionKeys(data, seal).BuildServiceProvider();
        return use(services.GetRequiredService<IDataProtectionProvider>().CreateProtector("session"));
    }
}
