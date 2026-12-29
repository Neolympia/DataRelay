using System.Diagnostics.Metrics;

namespace DataRelay.Engine.Observability;

// How long a run's phases take, for whoever attaches to the process with
// dotnet-counters or an OpenTelemetry listener; with nobody listening a
// measurement costs a check and nothing is kept. Only phases that completed
// are recorded: a timeout or a superseded run would measure the budget or
// the newer request, not the PLC or the database.
internal static class RunMetrics
{
    public const string MeterName = "DataRelay.Engine";

    // The names a phase is recorded under.
    public const string Confirm = "confirm";
    public const string Clear = "clear";
    public const string Read = "read";
    public const string Execute = "execute";
    public const string Write = "write";
    public const string Answer = "answer";

    private static readonly Meter Meter = new(MeterName);

    private static readonly Histogram<double> PhaseDuration = Meter.CreateHistogram<double>(
        "datarelay.run.phase.duration", "s", "One phase of a run: confirming its start, clearing the last answer, a block, or the answer.");

    private static readonly Histogram<double> RunDuration = Meter.CreateHistogram<double>(
        "datarelay.run.duration", "s", "A run from its start to its answer written.");

    // Tags is the number of PLC tags the phase reads or writes; a procedure
    // has none and is recorded with zero.
    public static void Phase(string transaction, string phase, int tags, TimeSpan duration)
    {
        if (PhaseDuration.Enabled)
        {
            PhaseDuration.Record(
                duration.TotalSeconds,
                new KeyValuePair<string, object?>("transaction", transaction),
                new KeyValuePair<string, object?>("phase", phase),
                new KeyValuePair<string, object?>("tags", tags));
        }
    }

    public static void Run(string transaction, bool succeeded, TimeSpan duration)
    {
        if (RunDuration.Enabled)
        {
            RunDuration.Record(
                duration.TotalSeconds,
                new KeyValuePair<string, object?>("transaction", transaction),
                new KeyValuePair<string, object?>("outcome", succeeded ? "succeeded" : "failed"));
        }
    }
}
