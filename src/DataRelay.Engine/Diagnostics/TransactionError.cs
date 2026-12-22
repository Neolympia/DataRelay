namespace DataRelay.Engine.Diagnostics;

// Detail is the technical context (a tag address, a procedure name, the
// text of an exception). It is not the operator-facing message: that gets
// composed later from the code, in English, with Detail slotted in where the
// resource string asks for it.
public sealed record TransactionError(ErrorCode Code, string Detail);
