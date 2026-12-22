using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.SmokeTests;

// The variables of the data blocks the bench PLC carries, optimized, in
// the address form a station writes them in, Block.Member. "Batch" holds
// one complete transaction's worth for the engine tests, plus Many :
// Array[0..1999] of Int to outgrow the PLC's per-request limit; "Echo"
// holds another for the end-to-end run against SQL Server.
// Strings are String[64], the length the stations declare.
internal static class BenchTags
{
    public const string BatchTrigger = "Batch.Trigger";
    public const string BatchInput = "Batch.In";
    public const string BatchOutput = "Batch.Out";
    public const string BatchDone = "Batch.Done";
    public const string BatchError = "Batch.Error";
    public const string BatchErrorCode = "Batch.ErrorCode";
    public const string BatchErrorMessage = "Batch.ErrorMessage";

    public const int BatchManyLength = 2000;

    public const string EchoTrigger = "Echo.Trigger";
    public const string EchoInput = "Echo.Input";
    public const string EchoLabel = "Echo.Label";
    public const string EchoDoubled = "Echo.Doubled";
    public const string EchoLabelUpper = "Echo.LabelUpper";
    public const string EchoDone = "Echo.Done";
    public const string EchoError = "Echo.Error";
    public const string EchoErrorCode = "Echo.ErrorCode";
    public const string EchoErrorMessage = "Echo.ErrorMessage";

    public static string BatchMany(int index) => $"Batch.Many[{index}]";

    // "Types" holds one member of every type DataRelay knows, named after it.
    public static string TypesMember(PlcType type) => $"Types.A{type}";

    // "Arrays" holds an Array[1..10] of every type DataRelay knows, named
    // after it, the texts String[8] and WString[8].
    public static string ArraysMember(PlcType type) => $"Arrays.A{type}";

    public const int ArraysLength = 10;
    public const int ArraysTextLength = 8;

    // The same variable as a test session reads or writes it directly, playing
    // the PLC program's side of a run.
    public static PlcTag Tag(string node, PlcType type, int? maxLength = null) =>
        new(SiemensController.Instance.Canonical(node)!, type, maxLength);
}
