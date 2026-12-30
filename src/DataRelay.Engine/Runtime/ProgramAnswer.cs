using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Runtime;

// What a program hands back to the PLC: the last answer cleared when a run
// starts, then the run's outcome with the resets its end names, reported
// to the log, the metrics and the station's observer. Both writes belong to
// no block, so they run under the station's answer timeout.
internal sealed partial class ProgramAnswer(TransactionProgram program, IPlcSession plc, RunnerContext context, TimeSpan answerTimeout)
{
    private readonly ILogger _logger = context.Logger;

    private string Name => program.Name;

    // The PLC program is meant to clear the last answer before starting a
    // run; the engine does it too rather than rely on it. Spent is what
    // confirming the start took of the timeout.
    public async Task ClearAsync(TimeSpan spent, CancellationToken ct)
    {
        if (program.End is { Answers: true } end)
        {
            List<PlcValueWrite> clear = Answer(end, null, string.Empty);
            await Phase.MeasuredAsync(Name, RunMetrics.Clear, clear.Count, answerTimeout > spent ? answerTimeout - spent : TimeSpan.Zero, ErrorCode.WriteTimeout, token => plc.WriteAsync(clear, token), ct);
        }
    }

    // The fault when even the answer could not be written, which leaves the
    // PLC without one; null once the outcome is written and reported. A run
    // superseded meanwhile throws OperationCanceledException, and reports
    // nothing.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "The answer is the last line of the fail-safe path; anything that escapes here must become a fault, not an unobserved exception.")]
    public async Task<TransactionError?> GiveAsync(TransactionError? error, long startedAt, CancellationToken ct)
    {
        TimeSpan duration = Stopwatch.GetElapsedTime(startedAt);
        ProgramEnd? end = program.End;
        string message = error is null || end?.ErrorMessage is null ? string.Empty : DiagnosticFormatter.Format(error, end.ErrorMessage.Type.LastCharacter, end.ErrorMessage.MaxLength);

        try
        {
            if (end is not null)
            {
                List<PlcValueWrite> writes = Answer(end, error, message, done: error is null);

                // The watch is not told what the resets write: a start is a
                // passage the engine has seen, and a start condition made true
                // again before it was seen false is still the request just
                // answered, left to the PLC's timeout.
                writes.AddRange(end.Resets.Select(reset => new PlcValueWrite(reset.Tag, reset.Value)));
                if (writes.Count > 0)
                {
                    await Phase.MeasuredAsync(Name, RunMetrics.Answer, writes.Count, answerTimeout, ErrorCode.WriteTimeout, token => plc.WriteAsync(writes, token), ct);
                }
            }

            RunMetrics.Run(Name, error is null, Stopwatch.GetElapsedTime(startedAt));

            if (error is null)
            {
                Log.RunSucceeded(_logger, Name);
                context.Observer.RunSucceeded(Name, duration);
            }
            else
            {
                Log.RunFailed(_logger, Name, (int)error.Code, error.Detail);
                context.Observer.RunFailed(Name, duration, DiagnosticFormatter.Format(error));
            }

            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            string detail = ex is TransactionException te ? te.Error.Detail : ex.Message;
            Log.AnswerFailed(_logger, ex, Name, detail);
            return new TransactionError(ErrorCode.HandshakeWriteFailed, detail);
        }
    }

    // The answer tags the end names, for one state: cleared (no error, not
    // done), succeeded (done) or failed (error, code and message set).
    private static List<PlcValueWrite> Answer(ProgramEnd end, TransactionError? error, string message, bool done = false)
    {
        List<PlcValueWrite> writes = [];
        if (end.Done is { } doneTag)
        {
            writes.Add(new PlcValueWrite(doneTag, done));
        }

        if (end.Error is { } errorTag)
        {
            writes.Add(new PlcValueWrite(errorTag, error is not null));
        }

        if (end.ErrorCode is { } codeTag)
        {
            writes.Add(new PlcValueWrite(codeTag, PlcValues.ToIntegerTag((int)(error?.Code ?? ErrorCode.None), codeTag.Type)));
        }

        if (end.ErrorMessage is { } messageTag)
        {
            writes.Add(new PlcValueWrite(messageTag, message));
        }

        return writes;
    }

    private static partial class Log
    {
        [LoggerMessage(1101, LogLevel.Information, "Transaction {Transaction}: run succeeded.")]
        public static partial void RunSucceeded(ILogger logger, string transaction);

        [LoggerMessage(1102, LogLevel.Warning, "Transaction {Transaction}: run failed with code {Code}: {Detail}")]
        public static partial void RunFailed(ILogger logger, string transaction, int code, string detail);

        [LoggerMessage(1106, LogLevel.Critical, "Transaction {Transaction}: the answer could not be written, the PLC is left without one: {Detail}")]
        public static partial void AnswerFailed(ILogger logger, Exception exception, string transaction, string detail);
    }
}
