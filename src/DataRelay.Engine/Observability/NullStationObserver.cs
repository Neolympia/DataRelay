using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Observability;

// The station observer that discards every report, for anything that runs
// a station without watching it, tests included.
internal sealed class NullStationObserver : IStationObserver
{
    public static NullStationObserver Instance { get; } = new();

    public void Connecting()
    {
    }

    public void Connected()
    {
    }

    public void Disconnected(string? reason)
    {
    }

    public void CredentialUnusable(string reason)
    {
    }

    public void Warned(PlcWarning warning)
    {
    }

    public void RunStarted(string transaction)
    {
    }

    public void RunSucceeded(string transaction, TimeSpan duration)
    {
    }

    public void RunFailed(string transaction, TimeSpan duration, string message)
    {
    }

    public void RunSuperseded(string transaction)
    {
    }

    public void Revised(Station station, IReadOnlyCollection<string> restarted)
    {
    }
}
