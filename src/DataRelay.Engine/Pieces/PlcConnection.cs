namespace DataRelay.Engine.Pieces;

// How a PLC is reached over one protocol, validated. Each protocol has its
// own; what the rest of the engine needs from any of them is here. Which
// protocol it is PlcLink holds beside it.
public abstract record PlcConnection
{
    // The PLC's address as written, for whoever reads the station.
    public abstract string Address { get; }

    // Every value in it that names the plant, the address among them, for
    // the logs to hide (LogAliases): what else names it, such as a machine
    // in a network address, only its protocol knows.
    public abstract IReadOnlyList<string> Names { get; }
}
