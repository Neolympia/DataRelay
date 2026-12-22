using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Pieces;

// The data types of a kind of PLC, as a station's tags and variables write
// them.
public interface IPlcTypes
{
    // Every type the controller has, for whoever lists them.
    IReadOnlyList<PlcType> All { get; }

    // The type as written, or null with the reason in errors at the path,
    // under one of the controller's codes.
    PlcType? Parse(string written, string path, List<ConfigurationError> errors);
}
