using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Programs.Reading;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;

namespace DataRelay.WebStudio.Stations;

// Whether a station's execute blocks still name their procedures as the
// database declares them, checked as the station is applied. A database that
// answers stops a station whose blocks name a procedure wrongly or one it
// cannot see, since every run would fail. One that does not answer within
// the wait does not stop it: a server down for maintenance must not keep a
// plant from being changed, so the procedures left unchecked are named
// instead. The wait covers the whole station, however many procedures it
// calls, so applying never hangs on the database for longer. A provider that
// cannot tell a procedure's parameters leaves them all unchecked, saying so
// once in the result rather than at every block.
public sealed class SignatureCheck(TimeSpan? wait = null)
{
    private readonly TimeSpan _wait = wait ?? ProcedureSignatures.DatabaseWait;

    public async Task<SignatureCheckResult> CheckAsync(Station station, Secret connection, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(connection);

        List<(string Path, ExecuteStep Step)> blocks = [.. station.Transactions.SelectMany((transaction, i) => transaction.Steps
            .Select((step, j) => (Path: $"Transactions[{i}].Steps[{j}].Execute", Step: step as ExecuteStep))
            .Where(block => block.Step is not null)
            .Select(block => (block.Path, block.Step!)))];

        string[] procedures = [.. blocks.Select(block => block.Step.Procedure).Distinct(StringComparer.Ordinal)];
        IDatabaseProvider provider = station.Database.Provider;
        if (provider.Signatures is not { } reader)
        {
            return new SignatureCheckResult([], [], procedures, Offered: false);
        }

        Dictionary<string, SignatureLookup?> lookups = await LookUpAsync(reader, procedures, connection, ct);
        var named = new Dictionary<string, object> { ["provider"] = provider.Title };

        // A file may call one procedure thousands of times and each call leave
        // out all its parameters: what is found is counted by the blocks times
        // the parameters, and only the first of it is ever put in words.
        ErrorList errors = [];
        ErrorList warnings = [];
        Dictionary<string, SignatureComparison> comparisons = new(StringComparer.Ordinal);
        foreach ((string path, ExecuteStep step) in blocks)
        {
            switch (lookups[step.Procedure])
            {
                case SignatureFound found:
                    if (!comparisons.TryGetValue(step.Procedure, out SignatureComparison? comparison))
                    {
                        comparisons[step.Procedure] = comparison = new SignatureComparison(found.Parameters);
                    }

                    ILookup<string, string> places = PlacesOf(step, path);
                    foreach (SignatureFinding finding in comparison.Compare(step))
                    {
                        ErrorList list = finding.IsError ? errors : warnings;
                        if (!list.Full)
                        {
                            list.Add(Describe(finding, path, places, step.Procedure, provider.Types));
                        }
                        else if (!finding.IsError)
                        {
                            // Only more parameters left out can follow.
                            break;
                        }
                    }

                    break;
                case SignatureNotFound:
                    errors.Add(new ConfigurationError(
                        $"{path}.ProcedureName",
                        StationErrorCodes.SignatureNotFound,
                        $"No stored procedure '{step.Procedure}' that the station's login can see: it does not exist, or the login has no permission on it.",
                        new Dictionary<string, object> { ["procedure"] = step.Procedure }));
                    break;
                case SignatureUnreachable unreachable:
                    warnings.Add(new ConfigurationError(
                        $"{path}.ProcedureName",
                        StationErrorCodes.SignatureUnreachable,
                        $"{provider.Title} could not be reached ({unreachable.Detail}), so the parameters of {step.Procedure} were not checked.",
                        new Dictionary<string, object>(named) { ["detail"] = unreachable.Detail, ["procedure"] = step.Procedure }));
                    break;
                case SignatureLoginRefused refused:
                    warnings.Add(new ConfigurationError(
                        $"{path}.ProcedureName",
                        StationErrorCodes.SignatureLoginRefused,
                        $"{provider.Title} refused the station's login ({refused.Detail}), so the parameters of {step.Procedure} were not checked.",
                        new Dictionary<string, object>(named) { ["detail"] = refused.Detail, ["procedure"] = step.Procedure }));
                    break;
                default:
                    warnings.Add(new ConfigurationError(
                        $"{path}.ProcedureName",
                        StationErrorCodes.SignatureTimeout,
                        $"{provider.Title} did not answer in time, so the parameters of {step.Procedure} were not checked.",
                        new Dictionary<string, object>(named) { ["procedure"] = step.Procedure }));
                    break;
            }
        }

        List<string> notChecked = [.. procedures.Where(procedure => lookups[procedure] is null or SignatureUnreachable or SignatureLoginRefused)];
        return new SignatureCheckResult([.. errors], [.. warnings], notChecked, Offered: true);
    }

    // Null stands for a procedure the wait ran out on, before or while it
    // was read.
    private async Task<Dictionary<string, SignatureLookup?>> LookUpAsync(IProcedureSignatureReader reader, string[] procedures, Secret connection, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(_wait);

        Dictionary<string, SignatureLookup?> lookups = new(StringComparer.Ordinal);
        foreach (string procedure in procedures)
        {
            // A caller already gone would otherwise meet the cancelled limit
            // below and have its procedures marked unchecked.
            ct.ThrowIfCancellationRequested();
            try
            {
                lookups[procedure] = limit.IsCancellationRequested ? null : await reader.ReadAsync(connection, procedure, limit.Token);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                lookups[procedure] = null;
            }
        }

        return lookups;
    }

    // Where each parameter stands in the block, inputs first.
    private static ILookup<string, string> PlacesOf(ExecuteStep step, string path) =>
        step.Inputs.Select((input, k) => (input.Parameter, Path: $"{path}.Inputs[{k}]"))
            .Concat(step.Outputs.Select((output, k) => (output.Parameter, Path: $"{path}.Outputs[{k}]")))
            .ToLookup(entry => entry.Parameter, entry => entry.Path, StringComparer.Ordinal);

    // The parameter is named as the database's own messages write it.
    private static ConfigurationError Describe(SignatureFinding finding, string path, ILookup<string, string> places, string procedure, IParameterTypes types)
    {
        string at = places[finding.Parameter].FirstOrDefault() ?? path;
        string declared = finding.Declared?.TypeName ?? string.Empty;
        string parameter = types.Shown(finding.Parameter);
        Dictionary<string, object> values = new() { ["procedure"] = procedure, ["parameter"] = parameter };

        return finding.Mismatch switch
        {
            SignatureMismatch.UnknownParameter => new ConfigurationError(
                $"{at}.Parameter", StationErrorCodes.SignatureUnknownParameter, $"{procedure} has no parameter {parameter}.", values),
            SignatureMismatch.TypeDiffers => new ConfigurationError(
                $"{at}.Type",
                StationErrorCodes.SignatureTypeDiffers,
                $"{parameter} of {procedure} is {declared}; write that type.",
                new Dictionary<string, object>(values) { ["declared"] = declared }),
            SignatureMismatch.UnsupportedType => new ConfigurationError(
                $"{at}.Type",
                StationErrorCodes.SignatureUnsupportedType,
                $"{parameter} of {procedure} is {declared}, a type this version does not support.",
                new Dictionary<string, object>(values) { ["declared"] = declared }),
            SignatureMismatch.DirectionDiffers when finding.Declared!.IsOutput => new ConfigurationError(
                at,
                StationErrorCodes.SignatureBelongsInOutputs,
                $"{parameter} is an OUTPUT parameter of {procedure}: it belongs among the outputs.",
                values),
            SignatureMismatch.DirectionDiffers => new ConfigurationError(
                at,
                StationErrorCodes.SignatureBelongsInInputs,
                $"{parameter} is not an OUTPUT parameter of {procedure}: it belongs among the inputs.",
                values),
            _ => new ConfigurationError(
                path,
                StationErrorCodes.SignatureExtraParameter,
                $"{procedure} also takes {parameter} ({declared}); the call uses its default, or fails if it has none.",
                new Dictionary<string, object>(values) { ["declared"] = declared })
        };
    }
}
