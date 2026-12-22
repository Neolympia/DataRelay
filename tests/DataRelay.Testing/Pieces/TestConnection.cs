using DataRelay.Engine.Pieces;

namespace DataRelay.Testing;

// A PLC reached over a test protocol at the host given.
public sealed record TestConnection(string Machine = "plc") : PlcConnection
{
    public override string Address => $"test://{Machine}";

    public override IReadOnlyList<string> Names => [Address, Machine];
}
