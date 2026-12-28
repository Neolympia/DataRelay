using System.Diagnostics;
using Xunit;

namespace DataRelay.WebStudio.Tests.Commands;

// A folder's name that leads to another folder.
internal static class FolderLink
{
    // A junction on Windows, which any account may make.
    public static void Make(string at, string to)
    {
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(at, to);
            return;
        }

        using Process made = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", at, to]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        made.WaitForExit();
        Assert.Equal(0, made.ExitCode);
    }
}
