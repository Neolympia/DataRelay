using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Unlock;

// The data key's file as it is on disk, read for what it is kept under.
public static class KeyFile
{
    // Null when the file cannot be read: one out of reach says nothing about
    // whether it holds slots. Throws InvalidOperationException when nothing
    // on this system keeps the key, which no caller should meet.
    public static byte[]? Read(DataSeal seal)
    {
        ArgumentNullException.ThrowIfNull(seal);
        string path = seal.KeyFile ?? throw new InvalidOperationException("Nothing on this system keeps the data key.");
        try
        {
            return File.ReadAllBytes(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
