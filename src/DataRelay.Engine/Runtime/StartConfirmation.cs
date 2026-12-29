using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Programs.Running;

namespace DataRelay.Engine.Runtime;

// Reads again the tags a start is confirmed on, alone or with the first READ
// of the blocks. Alone it shares the answer timeout with the clearing of the
// last answer that follows, so a run's timeouts still add up to what the PLC
// was told to wait.
internal sealed class StartConfirmation
{
    // What a first READ may weigh to go along: about the time of the round
    // trip it saves, on a PLC that takes some 0.02 ms for each tag.
    private const int MostTags = 100;
    private const int MostContent = 5000;

    private readonly string _transaction;
    private readonly IPlcSession _plc;
    private readonly TimeSpan _answerTimeout;

    // The same lists at every start, so the session prepares each request once.
    private readonly IReadOnlyList<PlcTag> _compared;
    private readonly IReadOnlyList<PlcTag> _withFirstRead = [];
    private readonly ReadStep? _firstRead;

    public StartConfirmation(TransactionProgram program, IReadOnlyList<PlcTag> compared, IPlcSession plc, TimeSpan answerTimeout)
    {
        _transaction = program.Name;
        _plc = plc;
        _answerTimeout = answerTimeout;
        _compared = compared;
        if (program.Steps.Count > 0 && program.Steps[0] is ReadStep first && IsShort(first))
        {
            _firstRead = first;
            _withFirstRead = [.. compared, .. first.Tags.Select(tag => tag.Tag)];
        }
    }

    // With alone false a run is still in flight, and what the blocks read has
    // to wait for what it may yet write.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A start that could not be confirmed must reach the run's answer whatever went wrong; the failure is reported to the PLC, not swallowed.")]
    public async Task<ConfirmedStart> ReadAsync(StartRequest request, bool alone, CancellationToken ct)
    {
        long startedAt = Stopwatch.GetTimestamp();
        ReadStep? along = alone ? _firstRead : null;
        try
        {
            IReadOnlyList<PlcTag> tags = along is null ? _compared : _withFirstRead;
            IReadOnlyList<object?> values = await Phase.MeasuredAsync(
                _transaction,
                along is null ? RunMetrics.Confirm : RunMetrics.Read,
                tags.Count,
                along?.Timeout ?? _answerTimeout,
                ErrorCode.ReadTimeout,
                token => _plc.ReadAsync(tags, token),
                ct);
            return new ConfirmedStart(
                request.Confirmed([.. values.Take(_compared.Count)]),
                null,
                along is null ? null : [.. values.Skip(_compared.Count)],
                Stopwatch.GetElapsedTime(startedAt));
        }
        catch (TransactionException ex)
        {
            return Failed(ex.Error);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return Failed(new TransactionError(ErrorCode.UnexpectedFailure, ex.Message));
        }

        ConfirmedStart Failed(TransactionError error) => new(true, error, null, Stopwatch.GetElapsedTime(startedAt));
    }

    private static bool IsShort(ReadStep read) =>
        read.Tags.Count <= MostTags && read.Tags.Sum(tag => (long)(tag.Tag.Elements ?? 1) * (tag.Tag.MaxLength ?? 1)) <= MostContent;
}
