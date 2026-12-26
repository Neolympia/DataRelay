namespace DataRelay.Engine.Diagnostics;

// Every value is written to the PLC's ErrorCode tag and shown to operators, so
// a code, once published, keeps its number forever. New codes are appended
// inside their origin's block; nothing is ever reused or shifted.
public enum ErrorCode
{
    None = 0,

    PlcReadFailed = 10001,
    PlcWriteFailed = 10002,
    PlcConnectFailed = 10004,
    PlcTagNotFound = 10005,
    PlcWatchFailed = 10006,

    ProcedureFailed = 20001,
    DatabaseUnreachable = 20002,

    HandshakeWriteFailed = 30001,

    ValueNotConvertible = 40001,
    TriggerValueIncomparable = 40002,
    PacketKeyMissing = 40003,
    PacketNotJson = 40004,
    PacketTooLarge = 40005,

    ReadTimeout = 50001,
    ExecuteTimeout = 50002,
    WriteTimeout = 50003,

    UnexpectedFailure = 90001
}
