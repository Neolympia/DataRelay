using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Pieces;

// One way of reaching a PLC, as the catalog lists it: what validation needs
// to know of it, with no engine running and nothing opened. A station names
// it by its section of the "plc" part, which only the protocol reads, and
// the controllers it speaks to are those its bridges name
// (PieceCatalog.Bridges). What it runs with it prepares at the engine's
// start (PrepareAsync), and a host puts that to work as IRunningProtocol.
public interface IPlcProtocol : ISectionPiece<PlcConnection>
{
    // The most elements of an array one of its messages carries, so the
    // most a tag holds: at least one, as the catalog requires.
    int MostArrayElements { get; }

    // The intervals, in milliseconds, a session reads a watched tag at when
    // a transaction's Overclock asks for it (IPlcSession.WatchAsync); none
    // when it offers no Overclock.
    IReadOnlyList<int> OverclockIntervals { get; }

    // The most tags one station's start conditions watch in all, counted
    // condition by condition: at least one. A station needs a watch for
    // each transaction, so it bounds the transactions too.
    int MostWatchedTags { get; }

    // The lowest level its library's own logs get through at, by the
    // category they are written under, whatever the configuration asks: a
    // library that narrates what a station already reports in one line, or
    // writes below some level names the aliases do not know, is quietened by
    // its protocol, not by a host that would have to know it
    // (EngineSetup.QuietPieces).
    IReadOnlyDictionary<string, LogLevel> LogFloors { get; }

    // The PLC's address as the section writes it, valid or not, for a list of
    // stations that shows drafts too.
    string? AddressWritten(JsonElement section);

    // The machine that address names, an IP address or a name the network
    // resolves, so that a device found is told as a station's; null when it
    // names none.
    string? HostWritten(JsonElement section);

    // The field of its section that holds the PLC's address.
    SectionField Address { get; }

    // The other fields of its section a person sets, in the order shown.
    IReadOnlyList<SectionField> Fields { get; }

    // The section of a new station whose PLC is at the address a person
    // typed, completed as Completed does, with the rest of it set as the
    // protocol advises.
    JsonElement NewSection(string address);

    // The section with the address a person typed made the one the file
    // holds, as people type a PLC's address the way they know it; as written
    // when it does not read.
    JsonElement Completed(JsonElement section);

    // What it needs at work, prepared once at the engine's start; a fault
    // that stops every station of the protocol stops the start.
    Task<IPreparedProtocol> PrepareAsync(ProtocolStart start, CancellationToken ct);

    // Whether a file of its folder (ProtocolStart.Folder), by its path there
    // with '/' between folders, belongs in a copy that brings DataRelay back
    // as the PLCs already know it: what it is and whom it trusts, not a
    // record of attempts.
    bool IsKept(string path);
}
