using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using DataRelay.Engine.Secrets;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

// The installed program run as a process, on an installation of its own in a
// folder: the data and stations folders inside it, a key handed over where
// the system takes it from that variable, and a free local port.
public sealed class InstalledProgram
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    private readonly Dictionary<string, string> _environment;

    public InstalledProgram(string root)
    {
        string credentials = Path.Combine(root, "credentials");
        Directory.CreateDirectory(credentials);
        File.WriteAllBytes(Path.Combine(credentials, HandedOverKeyKeeper.CredentialName), RandomNumberGenerator.GetBytes(DataSeal.KeySize));
        Data = Path.Combine(root, "data");
        Stations = Path.Combine(root, "config");
        Port = FreePort();
        _environment = new Dictionary<string, string>
        {
            [HandedOverKeyKeeper.DirectoryVariable] = credentials,
            ["DATARELAY_DATA"] = Data,
            ["DATARELAY_CONFIG"] = Stations,
            ["DATARELAY_PORT"] = Port.ToString(CultureInfo.InvariantCulture),
        };
    }

    public string Data { get; }

    public string Stations { get; }

    // The local port the studio listens on with the web.
    public int Port { get; }

    // Whether anything accepts a connection on the local port now.
    public async Task<bool> AnswersOnPortAsync()
    {
        using var client = new TcpClient();
        try
        {
            await client.ConnectAsync(IPAddress.Loopback, Port, Ct);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    // A variable of the program's environment set, or set again, for the
    // runs that follow.
    public void Set(string name, string value) => _environment[name] = value;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // The program's output, standard and error together, until it exits, or
    // until a line holds the text awaited and two seconds more have passed,
    // when it is stopped. The input, when there is one, is written as one
    // line, or one for each line it holds.
    public async Task<(int ExitCode, string Output)> RunAsync(string? untilSeen, string? input, params string[] arguments)
    {
        await using Launched launched = await LaunchAsync(input, arguments);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Patience);
        try
        {
            if (untilSeen is null)
            {
                await launched.Process.WaitForExitAsync(timeout.Token);
            }
            else
            {
                await launched.SeenAsync(untilSeen, timeout.Token);
                await Task.Delay(TimeSpan.FromSeconds(2), Ct);
            }
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
        }

        await launched.StopAsync();
        return (launched.Process.ExitCode, launched.Output);
    }

    // The program left running once a line holds the text awaited, for the
    // terminal's commands to reach over its local channel; stopped when
    // disposed. Fails when the text is not seen in time.
    public async Task<IAsyncDisposable> StartAsync(string untilSeen, params string[] arguments)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(Patience);
#pragma warning disable CA2000 // disposed below unless handed to the caller, which the analyzer cannot follow
        Launched launched = await LaunchAsync(null, arguments);
#pragma warning restore CA2000
        bool started = false;
        try
        {
            await launched.SeenAsync(untilSeen, timeout.Token);
            started = true;
            return launched;
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            throw new TimeoutException($"DataRelay did not write '{untilSeen}': {launched.Output}");
        }
        finally
        {
            if (!started)
            {
                await launched.DisposeAsync();
            }
        }
    }

    private async Task<Launched> LaunchAsync(string? input, string[] arguments)
    {
        var start = new ProcessStartInfo("dotnet")
        {
            RedirectStandardInput = input is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "DataRelay.dll"));
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach ((string name, string value) in _environment)
        {
            start.Environment[name] = value;
        }

        var launched = new Launched(new Process { StartInfo = start });
        try
        {
            launched.Process.Start();
            launched.Process.BeginOutputReadLine();
            launched.Process.BeginErrorReadLine();
            if (input is not null)
            {
                await launched.Process.StandardInput.WriteLineAsync(input);
                launched.Process.StandardInput.Close();
            }

            return launched;
        }
        catch
        {
            await launched.DisposeAsync();
            throw;
        }
    }

    // A process of the program and every line it wrote so far.
    private sealed class Launched : IAsyncDisposable
    {
        private readonly StringBuilder _output = new();
        private readonly List<(string Text, TaskCompletionSource Seen)> _awaited = [];

        public Launched(Process process)
        {
            Process = process;
            process.OutputDataReceived += Read;
            process.ErrorDataReceived += Read;
        }

        public Process Process { get; }

        public string Output
        {
            get
            {
                lock (_output)
                {
                    return _output.ToString();
                }
            }
        }

        public Task SeenAsync(string text, CancellationToken cancel)
        {
            var seen = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_output)
            {
                if (_output.ToString().Contains(text, StringComparison.Ordinal))
                {
                    return Task.CompletedTask;
                }

                _awaited.Add((text, seen));
            }

            return seen.Task.WaitAsync(cancel);
        }

        // A process that never started has nothing to stop.
        public async Task StopAsync()
        {
            try
            {
                if (!Process.HasExited)
                {
                    Process.Kill(entireProcessTree: true);
                }
            }
            catch (InvalidOperationException)
            {
                return;
            }

            await Process.WaitForExitAsync(CancellationToken.None);
        }

        public async ValueTask DisposeAsync()
        {
            await StopAsync();
            Process.Dispose();
        }

        private void Read(object _, DataReceivedEventArgs line)
        {
            if (line.Data is null)
            {
                return;
            }

            lock (_output)
            {
                _output.AppendLine(line.Data);
                foreach ((string text, TaskCompletionSource seen) in _awaited.Where(awaited => line.Data.Contains(awaited.Text, StringComparison.Ordinal)))
                {
                    seen.TrySetResult();
                }
            }
        }
    }

    public static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
