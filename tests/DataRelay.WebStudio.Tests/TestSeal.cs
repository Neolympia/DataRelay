using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Tests;

// The data key for a test's folder, as the studio keeps it: in a subfolder of
// its own, made by the first save, and counting the folder's sealed files as
// kept under it.
internal static class TestSeal
{
    public static DataSeal In(string directory) => new(Path.Combine(directory, "secrets"), new PlainKeyKeeper(), directory);
}
