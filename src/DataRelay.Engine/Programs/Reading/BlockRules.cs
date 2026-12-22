using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Programs.Reading;

// What every block of a transaction checks the same way: its time limit,
// the entries its lists hold, the names of procedure parameters and where
// a value comes from.
internal static class BlockRules
{
    internal static TimeSpan Timeout(int? milliseconds, TimeSpan fallback, string path, List<ConfigurationError> errors)
    {
        return milliseconds is null ? fallback : FieldRules.ParsePositiveMilliseconds(milliseconds.Value, $"{path}.TimeoutMs", errors);
    }

    // The contracts say a list holds entries, but a file can still hold
    // [null]; that is the file's mistake to report, never the validator's
    // own failure.
    internal static T? Present<T>(T? entry, string path, string code, string what, List<ConfigurationError> errors)
        where T : class
    {
        if (entry is null)
        {
            errors.Add(new ConfigurationError(path, code, $"The {what} is missing."));
        }

        return entry;
    }

    // That a value is given one way, from a datum or fixed, and that a datum
    // it names has a value above; datum is null for a fixed value. What the
    // value must be is the caller's, which may not know it.
    internal static bool TakeSource(string? from, string? value, string path, DataScope scope, List<ConfigurationError> errors, out Datum? datum)
    {
        datum = null;
        bool hasFrom = !string.IsNullOrWhiteSpace(from);
        if (hasFrom == (value is not null))
        {
            errors.Add(new ConfigurationError(path, ProgramCodes.SourceBothOrNeither, "Give either a named value (From) or a fixed value (Value), not both."));
            return false;
        }

        if (!hasFrom)
        {
            return true;
        }

        string name = from!.Trim();
        if (!scope.TryUse(name, out Datum used))
        {
            errors.Add(new ConfigurationError(
                $"{path}.From",
                ProgramCodes.SourceNoValue,
                $"'{name}' has no value here; only names given a value by a block above can be used.",
                new Dictionary<string, object> { ["name"] = name }));
            return false;
        }

        datum = used;
        return true;
    }

    // A value comes from a datum above, whose kind must fit where it goes, or
    // is fixed and converted here for good. Never both, never neither. A
    // datum whose shape is not known fits anywhere: what it holds is checked
    // once its type is read.
    internal static T? ParseSource<T>(
        string? from,
        string? value,
        string path,
        DataScope scope,
        List<ConfigurationError> errors,
        Func<DatumShape, bool> fits,
        Func<string, object?> convert,
        SourceTarget target,
        Func<Datum, T> fromDatum,
        Func<Constant, T> fixedValue)
        where T : class
    {
        if (!TakeSource(from, value, path, scope, errors, out Datum? datum))
        {
            return null;
        }

        if (datum is not null)
        {
            if (datum.Shape is { } shape && !fits(shape))
            {
                errors.Add(target.DatumRefused(datum.Name, shape, $"{path}.From"));
                return null;
            }

            return fromDatum(datum);
        }

        if (convert(value!) is { } converted)
        {
            return fixedValue(new Constant(converted));
        }

        errors.Add(target.ValueRefused(value!, $"{path}.Value"));
        return null;
    }
}
