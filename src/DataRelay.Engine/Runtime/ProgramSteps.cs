using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Programs.Running;

namespace DataRelay.Engine.Runtime;

// A program's blocks run top to bottom for one run. A run superseded
// stops at the first safe point: a block not yet begun does not begin, a
// procedure already running finishes, since only its own timeout cuts off
// what reached the database. The caller tells a superseded run by its token.
internal sealed class ProgramSteps
{
    private readonly TransactionProgram _program;
    private readonly ProgramShape _shape;
    private readonly IPlcSession _plc;
    private readonly RunnerContext _context;

    // The same list for a block on every run, so the session can prepare
    // its read request once and reuse it.
    private readonly Dictionary<ReadStep, IReadOnlyList<PlcTag>> _reads;

    public ProgramSteps(TransactionProgram program, IPlcSession plc, RunnerContext context)
    {
        _program = program;
        _shape = new ProgramShape(program);
        _reads = program.Steps.OfType<ReadStep>().ToDictionary<ReadStep, ReadStep, IReadOnlyList<PlcTag>>(
            step => step,
            step => (IReadOnlyList<PlcTag>)[.. step.Tags.Select(tag => tag.Tag)],
            System.Collections.Generic.ReferenceEqualityComparer.Instance);
        _plc = plc;
        _context = context;
    }

    private string Name => _program.Name;

    // FirstRead holds the first block's values when they came with the start's
    // confirmation; that block then asks the PLC for nothing.
    public async Task RunAsync(IReadOnlyList<object?>? firstRead, CancellationToken ct)
    {
        var run = new ProgramRun(_shape, _program);
        foreach (ProgramStep step in _program.Steps)
        {
            if (ct.IsCancellationRequested)
            {
                return;
            }

            if (firstRead is not null && step is ReadStep first)
            {
                Take(first, firstRead, run);
                firstRead = null;
                continue;
            }

            await StepAsync(step, run, ct);
        }
    }

    private static void Take(ReadStep read, IReadOnlyList<object?> values, ProgramRun run)
    {
        for (int i = 0; i < values.Count; i++)
        {
            run.Assign(read.Tags[i].As, values[i], $"'{read.Tags[i].As}'");
        }
    }

    private async Task StepAsync(ProgramStep step, ProgramRun run, CancellationToken ct)
    {
        switch (step)
        {
            case ReadStep read:
                {
                    IReadOnlyList<PlcTag> tags = _reads[read];
                    IReadOnlyList<object?> values = await Phase.MeasuredAsync(Name, RunMetrics.Read, tags.Count, read.Timeout, ErrorCode.ReadTimeout, token => _plc.ReadAsync(tags, token), ct);
                    Take(read, values, run);
                    break;
                }

            case ExecuteStep execute:
                {
                    ProcedureCall call = new(
                        execute.Procedure,
                        [.. execute.Inputs.Select(input => new CallInput(input.Parameter, input.Type, run.ParameterValue(input)))],
                        [.. execute.Outputs.Select(output => new CallOutput(output.Parameter, output.Type))]);

                    // Once the procedure is running it answers only to its own
                    // timeout: a newer request no longer stops it, it only makes
                    // its result stale, which the next block checks.
                    IReadOnlyList<object?> outputs = await Phase.MeasuredAsync(
                        Name, RunMetrics.Execute, 0, execute.Timeout, ErrorCode.ExecuteTimeout, token => CallGatedAsync(call, token, ct), CancellationToken.None);

                    if (ct.IsCancellationRequested)
                    {
                        return;
                    }

                    // Every output the signature names has to come back, or the
                    // blocks below would work from a value nobody gave.
                    if (outputs.Count != execute.Outputs.Count)
                    {
                        throw new TransactionException(new TransactionError(
                            ErrorCode.ProcedureFailed,
                            $"{execute.Procedure} returned {outputs.Count} values for the {execute.Outputs.Count} outputs its signature names."));
                    }

                    for (int i = 0; i < outputs.Count; i++)
                    {
                        run.Receive(execute.Outputs[i], outputs[i]);
                    }

                    break;
                }

            case SetStep set:
                run.Set(set);
                break;

            case WriteStep write:
                {
                    List<PlcValueWrite> writes = [.. write.Tags.Select(tag => new PlcValueWrite(tag.Tag, run.TagValue(tag, write.FromPacket)))];
                    await Phase.MeasuredAsync(Name, RunMetrics.Write, writes.Count, write.Timeout, ErrorCode.WriteTimeout, token => _plc.WriteAsync(writes, token), ct);
                    break;
                }
        }
    }

    // Waiting for a turn at the database is still before anything happened
    // there, so a newer request can drop the run while it waits.
    private async Task<IReadOnlyList<object?>> CallGatedAsync(ProcedureCall call, CancellationToken phase, CancellationToken run)
    {
        using (var waiting = CancellationTokenSource.CreateLinkedTokenSource(phase, run))
        {
            await _context.ExecuteGate.WaitAsync(waiting.Token);
        }

        try
        {
            return await _context.Executor.CallAsync(call, phase);
        }
        finally
        {
            _context.ExecuteGate.Release();
        }
    }
}
