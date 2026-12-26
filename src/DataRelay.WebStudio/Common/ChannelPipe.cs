using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace DataRelay.WebStudio.Common;

// The named pipe a running DataRelay listens on, as the file in its data
// folder says it: a name drawn anew each time it listens, and the account that
// owns the pipe. Any account of the computer may make a pipe, of any name: one
// that could be foreseen could be taken first, to keep DataRelay from starting
// or to be sent the passwords meant for it. Only whoever may read the data
// folder knows the name before the pipe is there; the owner tells DataRelay's
// pipe from one made later under a name it no longer uses.
[SupportedOSPlatform("windows")]
public sealed record ChannelPipe(string Name, SecurityIdentifier Owner)
{
    public static ChannelPipe New()
    {
        using WindowsIdentity self = WindowsIdentity.GetCurrent();
        return new ChannelPipe($"DataRelay-{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16))}", self.User!);
    }

    public void Write(string file) =>
        PrivateFile.Replace(file, stream => stream.Write(Encoding.UTF8.GetBytes($"{Name}\n{Owner.Value}\n")));

    // Null for a file that says something else.
    public static ChannelPipe? Read(string file)
    {
        if (File.ReadAllLines(file) is not [{ Length: > 0 } name, var owner])
        {
            return null;
        }

        try
        {
            return new ChannelPipe(name, new SecurityIdentifier(owner));
        }
        catch (ArgumentException)
        {
            return null;
        }
    }
}
