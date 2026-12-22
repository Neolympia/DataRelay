using DataRelay.Engine.Pieces;

namespace DataRelay.Controllers.Siemens;

// One of an S7-1500's data types, as SiemensTypes lists them: whatever
// carries its values to the PLC names it as one of those objects.
public sealed record SiemensType(string Name, ValueForm Form) : PlcType(Name, Form);
