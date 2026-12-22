using DataRelay.Contracts;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs.Reading;

// What one parameter's type asks of the values that go into it, and what
// the data that come out of it are.
internal abstract class ParameterRule
{
    // The input of the step the block becomes, given a value from a datum
    // above or fixed; null with the reason in errors, or when the type is
    // not read and no step comes of the block. A datum that may not fit is
    // a warning.
    public abstract ProcedureInput? Input(string parameter, ProcedureInputConfig config, string path, DataScope scope, List<ConfigurationError> errors, List<ConfigurationError> warnings);

    // The input that carries a packet, which travels as JSON text; null as
    // for any other input.
    public abstract ProcedureInput? PacketInput(string parameter, FromPacket packet, string path, List<ConfigurationError> errors, List<ConfigurationError> warnings);

    // Whether an output can come back as a packet, which it does as JSON text.
    public abstract bool ReturnsPacket(string shown, string path, List<ConfigurationError> errors);

    // The shape of a new datum an output fills, whose bytes become an array
    // of at most as many elements as the station's protocol carries, when
    // it is known; null when the type is not read.
    public abstract DatumShape? OutputShape(int? mostArrayElements);

    // The output of the step the block becomes; null when the type is not
    // read.
    public abstract ProcedureOutput? Output(string parameter, OutputDatum? to, string? toPacket);
}
