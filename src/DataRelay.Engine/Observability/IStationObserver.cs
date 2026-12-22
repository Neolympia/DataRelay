using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Observability;

// What a running station reports, and nothing about who listens. Calls land on
// hot paths - a start arriving, a run ending - so an implementation has to be
// quick and must never throw.
public interface IStationObserver
{
    void Connecting();

    void Connected();

    void Disconnected(string? reason);

    void CredentialUnusable(string reason);

    // What the session warns of, replacing its earlier warning of the same
    // code; the next connection starts again from none.
    void Warned(PlcWarning warning);

    void RunStarted(string transaction);

    void RunSucceeded(string transaction, TimeSpan duration);

    void RunFailed(string transaction, TimeSpan duration, string message);

    void RunSuperseded(string transaction);

    // A change applied transaction by transaction: the station keeps running
    // with this configuration, and only the transactions named in restarted
    // (changed or added) were stopped and started again.
    void Revised(Station station, IReadOnlyCollection<string> restarted);
}
