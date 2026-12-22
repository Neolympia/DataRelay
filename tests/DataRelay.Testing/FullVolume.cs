using System.Diagnostics;
using Xunit;

namespace DataRelay.Testing;

// A small volume of its own mounted at a folder, which a test fills to the
// last byte to see what DataRelay does on a full disk: NTFS on a virtual disk
// on Windows, a tmpfs on Linux. Making one takes an administrator (root), so
// without one the tests that need it are skipped. The virtual disks of two
// test processes are made and removed one at a time, as diskpart wants.
public sealed class FullVolume : IAsyncLifetime
{
    private const int SizeMb = 16;

    private readonly string _place = Path.Combine(Path.GetTempPath(), "DataRelayFullVolume", Guid.NewGuid().ToString("N"));
    private bool _mounted;

    // The folder the volume is mounted at.
    public string Root => Path.Combine(_place, "mount");

    private string Filler => Path.Combine(Root, "filler");

    private string VirtualDisk => Path.Combine(_place, "volume.vhdx");

    private static bool CanMount => Environment.IsPrivilegedProcess && (OperatingSystem.IsWindows() || OperatingSystem.IsLinux());

    public void SkipWhenAbsent() =>
        Assert.SkipWhen(!_mounted, "No volume of its own to fill: making one takes an administrator.");

    public ValueTask InitializeAsync()
    {
        if (!CanMount)
        {
            return ValueTask.CompletedTask;
        }

        Directory.CreateDirectory(Root);
        if (OperatingSystem.IsWindows())
        {
            OneAtATime(() => DiskPart(
                $"create vdisk file=\"{VirtualDisk}\" maximum={SizeMb} type=fixed",
                $"select vdisk file=\"{VirtualDisk}\"",
                "attach vdisk",
                "create partition primary",
                "format fs=ntfs quick",
                $"assign mount=\"{Root}\""));
        }
        else
        {
            Run("mount", "-t", "tmpfs", "-o", $"size={SizeMb}m", "tmpfs", Root);
        }

        _mounted = true;
        return ValueTask.CompletedTask;
    }

    // Every byte the volume has left taken by one file, in smaller and
    // smaller writes until not one more byte goes in.
    public void Fill()
    {
        using var filler = new FileStream(Filler, FileMode.Create, FileAccess.Write, FileShare.None, bufferSize: 0);
        for (int size = 1 << 20; size > 0; size /= 2)
        {
            byte[] chunk = new byte[size];
            try
            {
                while (true)
                {
                    filler.Write(chunk);
                }
            }
            catch (IOException)
            {
                // Full at this size; the next is half of it.
            }
        }
    }

    // Room again, once a megabyte goes in: NTFS hands a deleted file's
    // clusters back a moment after the delete, later under load.
    public void Free()
    {
        File.Delete(Filler);
        string probe = Path.Combine(Root, "probe");
        DateTime deadline = DateTime.UtcNow.AddSeconds(30);
        while (true)
        {
            try
            {
                File.WriteAllBytes(probe, new byte[1 << 20]);
                File.Delete(probe);
                return;
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(100);
            }
        }
    }

    public ValueTask DisposeAsync()
    {
        if (_mounted)
        {
            if (OperatingSystem.IsWindows())
            {
                OneAtATime(() => DiskPart($"select vdisk file=\"{VirtualDisk}\"", "detach vdisk"));
            }
            else
            {
                Run("umount", Root);
            }
        }

        if (Directory.Exists(_place))
        {
            Directory.Delete(_place, recursive: true);
        }

        return ValueTask.CompletedTask;
    }

    private static void OneAtATime(Action action)
    {
        using var turn = new Mutex(false, @"Global\DataRelayTestFullVolume");
        try
        {
            turn.WaitOne();
        }
        catch (AbandonedMutexException)
        {
            // A test process that died holding it hands the turn on.
        }

        try
        {
            action();
        }
        finally
        {
            turn.ReleaseMutex();
        }
    }

    private void DiskPart(params string[] commands)
    {
        string script = Path.Combine(_place, $"diskpart-{Guid.NewGuid():N}.txt");
        File.WriteAllLines(script, commands);
        Run("diskpart", "/s", script);
    }

    private static void Run(string program, params string[] arguments)
    {
        var start = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start)!;
        string output = process.StandardOutput.ReadToEnd() + process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{program} {string.Join(' ', arguments)} exited with {process.ExitCode}: {output}");
        }
    }
}
