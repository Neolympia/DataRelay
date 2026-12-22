using System.CommandLine;
using System.Globalization;
using System.Text;
using System.Text.Json;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;

namespace DataRelay.WebStudio.Commands;

// DataRelay state: the stations and their transactions as the dashboard
// shows them, once, or kept up to date with --watch.
public static class StateCommand
{
    private const string Path = "/api/state";

    // How often --watch reads the state again: the dashboard's own channel
    // pushes changes, which a terminal does not need faster than this.
    private static readonly TimeSpan WatchEvery = TimeSpan.FromSeconds(1);

    public static RouteCommand Make(CommandKit kit)
    {
        ArgumentNullException.ThrowIfNull(kit);
        var watch = new Option<bool>("--watch") { Description = "Keep showing the state, read again every second, until Ctrl+C; with --json, one line for each change." };
        RouteCommand command = kit.Answers(kit.SignsIn(new RouteCommand(
            "state",
            "Show the stations, their connection and their transactions' runs.",
            $"GET {Path}")));
        command.Options.Add(watch);
        kit.Runs(command, async (parsed, cancel) =>
        {
            await using StudioClient client = await kit.SignedInAsync(parsed, cancel);
            if (!parsed.GetValue(watch))
            {
                await kit.WriteAsync(parsed, await client.GetAsync(Path, cancel), Text);
                return;
            }

            // Ctrl+C is how --watch ends, not a command cut short.
            try
            {
                await WatchAsync(kit, parsed, client, cancel);
            }
            catch (OperationCanceledException) when (cancel.IsCancellationRequested)
            {
            }
        });
        return command;
    }

    private static async Task WatchAsync(CommandKit kit, ParseResult parsed, StudioClient client, CancellationToken cancel)
    {
        bool json = parsed.GetValue(kit.Json);
        string? shown = null;
        while (true)
        {
            string answer = await client.GetAsync(Path, cancel);
            if (answer != shown)
            {
                // A screen redrawn in place; a file or a pipe gets every
                // state one after the other.
                if (!json && kit.Terminal.Screen)
                {
                    await kit.Terminal.Out.WriteAsync("\u001b[2J\u001b[H", cancel);
                }

                await kit.WriteAsync(parsed, answer, Text);
                shown = answer;
            }

            await Task.Delay(WatchEvery, cancel);
        }
    }

    private static string Text(JsonElement answer)
    {
        EngineSnapshot state = answer.Deserialize<EngineSnapshot>(StudioClient.Wire)!;
        var text = new StringBuilder();
        if (state.Stations.Count == 0)
        {
            return $"No station runs.{Environment.NewLine}";
        }

        foreach (StationSnapshot station in state.Stations)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{station.Name}  {station.Status} since {Time(station.Since)}  {station.Address}");
            if (station.LastConnectionError is { } error)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"  Last connection error: {error}");
            }

            foreach (PlcWarning warning in station.Warnings)
            {
                string values = string.Join(", ", warning.Values.Select(value => $"{value.Key} {value.Value}"));
                text.AppendLine(CultureInfo.InvariantCulture, $"  Warning: {warning.Code}{(values.Length == 0 ? "" : $" ({values})")}");
            }

            foreach (TransactionSnapshot transaction in station.Transactions)
            {
                text.AppendLine(CultureInfo.InvariantCulture, $"  TX {transaction.Name}  {transaction.ProcedureName}  runs {transaction.Runs}  failures {transaction.Failures}{Last(transaction)}{Overclock(transaction)}");
                if (transaction.LastErrorMessage is { } failure)
                {
                    text.AppendLine(CultureInfo.InvariantCulture, $"     Last error: {failure}");
                }
            }
        }

        return text.ToString();
    }

    private static string Last(TransactionSnapshot transaction) => transaction.LastRunAt is { } at
        ? string.Create(CultureInfo.InvariantCulture, $"  last {transaction.LastOutcome} at {Time(at)}{(transaction.LastDurationMs is { } ms ? $" in {ms:0.#} ms" : "")}")
        : "";

    private static string Overclock(TransactionSnapshot transaction) => transaction.OverclockMs is { } ms
        ? string.Create(CultureInfo.InvariantCulture, $"  overclock {ms} ms")
        : "";

    // In this computer's time, as a person at its terminal reads a clock.
    private static string Time(DateTimeOffset at) => at.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
}
