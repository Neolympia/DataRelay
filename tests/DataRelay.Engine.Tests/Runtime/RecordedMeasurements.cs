using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using DataRelay.Engine.Observability;

namespace DataRelay.Engine.Tests.Runtime;

// What the engine's meter records for one transaction while it lives. Test
// classes run in parallel on the same meter, so only the named transaction's
// measurements are kept.
public sealed class RecordedMeasurements : IDisposable
{
    private readonly MeterListener _listener = new();
    private readonly ConcurrentQueue<Measurement> _measurements = new();

    public RecordedMeasurements(string transaction)
    {
        _listener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == RunMetrics.MeterName)
            {
                listener.EnableMeasurementEvents(instrument);
            }
        };
        _listener.SetMeasurementEventCallback<double>((instrument, value, tags, _) =>
        {
            Dictionary<string, object?> named = [];
            foreach (KeyValuePair<string, object?> tag in tags)
            {
                named[tag.Key] = tag.Value;
            }

            if (Equals(named.GetValueOrDefault("transaction"), transaction))
            {
                _measurements.Enqueue(new Measurement(instrument.Name, value, named));
            }
        });
        _listener.Start();
    }

    public IReadOnlyList<Measurement> Phases => [.. _measurements.Where(measurement => measurement.Instrument == "datarelay.run.phase.duration")];

    public IReadOnlyList<Measurement> Runs => [.. _measurements.Where(measurement => measurement.Instrument == "datarelay.run.duration")];

    public void Dispose() => _listener.Dispose();

    public sealed record Measurement(string Instrument, double Seconds, IReadOnlyDictionary<string, object?> Tags)
    {
        public object? this[string tag] => Tags.GetValueOrDefault(tag);
    }
}
