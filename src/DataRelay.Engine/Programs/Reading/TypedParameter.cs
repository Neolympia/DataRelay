using System.Diagnostics;
using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs.Reading;

// A parameter whose type its database provider has read: a datum of a kind
// that fits it, or a value its type reads; a packet only through text, which
// a sized text may be outgrown by. A value the type does not hold never goes
// in changed: the run stops.
internal sealed class TypedParameter(ParameterType type, string written, IParameterTypes types) : ParameterRule
{
    // A datum comes with its type, the form it goes to the database in. Its
    // shape is known: a datum has none only as the output of a parameter
    // whose type was not read, and a station reads every type or none.
    public override ProcedureInput? Input(string parameter, ProcedureInputConfig config, string path, DataScope scope, List<ConfigurationError> errors, List<ConfigurationError> warnings)
    {
        IInputSource? source = BlockRules.ParseSource<IInputSource>(
            config.From,
            config.Value,
            path,
            scope,
            errors,
            shape => DataTypes.Fits(shape.Kind, new DataKind(type.Family, IsArray: false)),
            type.Literal,
            SourceTarget.Parameter(type.Family),
            datum => new FromTypedData(datum.Name, datum.Shape ?? throw new UnreachableException($"'{datum.Name}' has no type in a station that reads them.")),
            constant => constant);
        if (source is null)
        {
            return null;
        }

        // A datum of a kind that fits may still hold a value the parameter
        // does not: told now, refused when a run gets there.
        if (source is FromTypedData from
            && Extremes.MayNotFit(type, from.Shape))
        {
            warnings.Add(new ConfigurationError(
                $"{path}.From",
                ProgramCodes.ExecuteInputMayNotFit,
                $"'{from.Name}' is {from.Shape.Text} and may not fit {written}; a run stops on a value that does not.",
                new Dictionary<string, object> { ["name"] = from.Name, ["type"] = from.Shape.Text, ["parameterType"] = written }));
        }

        return new ProcedureInput(parameter, types.Shown(parameter), type, source);
    }

    public override ProcedureInput? PacketInput(string parameter, FromPacket packet, string path, List<ConfigurationError> errors, List<ConfigurationError> warnings)
    {
        if (type.Family != ValueFamily.Text)
        {
            errors.Add(new ConfigurationError(
                $"{path}.Type",
                ProgramCodes.ExecutePacketInputNotText,
                $"A packet travels as JSON text, so this parameter must be a text type such as {types.UnboundedText}, not {written}.",
                new Dictionary<string, object> { ["type"] = written, ["unbounded"] = types.UnboundedText }));
            return null;
        }

        if (!type.Holds(Extremes.Unbounded(type)))
        {
            warnings.Add(new ConfigurationError(
                $"{path}.Type",
                ProgramCodes.ExecutePacketMayOutgrow,
                $"A packet can exceed {written}, and the run then stops; {types.UnboundedText} holds any size.",
                new Dictionary<string, object> { ["type"] = written, ["unbounded"] = types.UnboundedText }));
        }

        return new ProcedureInput(parameter, types.Shown(parameter), type, packet);
    }

    // What the object holds is the procedure's to say, at run time; here it
    // can only be text.
    public override bool ReturnsPacket(string shown, string path, List<ConfigurationError> errors)
    {
        if (type.Family == ValueFamily.Text)
        {
            return true;
        }

        errors.Add(new ConfigurationError(
            $"{path}.Type",
            ProgramCodes.ExecutePacketOutputNotText,
            $"A packet comes back as JSON text, so {shown} must be a text type such as {types.UnboundedText}, not {written}.",
            new Dictionary<string, object> { ["parameter"] = shown, ["type"] = written, ["unbounded"] = types.UnboundedText }));
        return false;
    }

    public override DatumShape? OutputShape(int? mostArrayElements) => DataTypes.OutputShape(type, written, mostArrayElements);

    public override ProcedureOutput? Output(string parameter, OutputDatum? to, string? toPacket) => new(parameter, types.Shown(parameter), type, to, toPacket);
}
