namespace DataRelay.Engine.Pieces;

// The length a text declares, for a protocol whose browse cannot tell it:
// PlcStringLength, PlcLengthUnknown, PlcNodeUnknown or PlcUnreachable. Found
// only through writes the PLC refuses; one it takes stops the search and is
// said. Probing is called as each write goes out, so a caller that stops
// waiting still knows how many reached the PLC. A cancellation comes out as
// one, and Wait says how long the search may take, connecting included.
public interface IPlcLengthProbe
{
    TimeSpan Wait { get; }

    Task<PlcBrowse> StringLengthAsync(PlcLink plc, string address, Action probing, CancellationToken ct);
}
