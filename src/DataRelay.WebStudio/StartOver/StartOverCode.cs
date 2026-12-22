using System.Text;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.StartOver;

// What proves that whoever starts over may: a code written, while the data key
// will not open, to a file in DataRelay's data folder, as private as the rest
// of it. Anyone signed in to this computer reaches the studio on localhost,
// and starting over leaves the first account to whoever creates it, so being
// at the computer is not enough. The local channel asks for none: it opens
// only to those who can read the file.
public sealed class StartOverCode(string dataDirectory)
{
    private const string FileName = "start-over-code.txt";

    public string Location => Path.Combine(dataDirectory, FileName);

    // A new one at every start that finds the key unreadable, so a code once
    // read does not stay good.
    public void WriteNew() => PrivateFile.Replace(Location, stream => stream.Write(Encoding.ASCII.GetBytes(OneTimeCode.New())));

    // A fresh installation has no data folder yet, and nothing to remove.
    public void Remove()
    {
        try
        {
            File.Delete(Location);
        }
        catch (DirectoryNotFoundException)
        {
        }
    }

    // Once the key has been put back or set aside, the code proves nothing
    // any more, and the next start removes it beside a key that opens: a file
    // that will not go now, held open by another program, is no reason to
    // call what was done failed, nor to leave whoever did it a task by hand.
    public void RemoveIfItCan()
    {
        try
        {
            Remove();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    public bool Matches(string? typed)
    {
        try
        {
            return OneTimeCode.Matches(File.ReadAllText(Location, Encoding.ASCII).Trim(), typed);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
