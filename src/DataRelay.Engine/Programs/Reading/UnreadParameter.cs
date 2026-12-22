using DataRelay.Contracts;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs.Reading;

// A parameter whose type was not read: any value is taken, from a datum
// that has one above or fixed, any packet goes in or out, and an output is a
// datum of a shape not known. Without the type the block becomes no step.
internal sealed class UnreadParameter : ParameterRule
{
    public static UnreadParameter Instance { get; } = new();

    private UnreadParameter()
    {
    }

    public override ProcedureInput? Input(string parameter, ProcedureInputConfig config, string path, DataScope scope, List<ConfigurationError> errors, List<ConfigurationError> warnings)
    {
        BlockRules.TakeSource(config.From, config.Value, path, scope, errors, out _);
        return null;
    }

    public override ProcedureInput? PacketInput(string parameter, FromPacket packet, string path, List<ConfigurationError> errors, List<ConfigurationError> warnings) => null;

    public override bool ReturnsPacket(string shown, string path, List<ConfigurationError> errors) => true;

    public override DatumShape? OutputShape(int? mostArrayElements) => null;

    public override ProcedureOutput? Output(string parameter, OutputDatum? to, string? toPacket) => null;
}
