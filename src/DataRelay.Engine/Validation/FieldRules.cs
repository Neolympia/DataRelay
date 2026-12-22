namespace DataRelay.Engine.Validation;

// The checks every part of a station file shares, whichever shape the part
// has: a value that must be there, a timeout, names that must not repeat.
// Each adds what it finds to the list and carries on, so a file comes back
// with every problem at once.
internal static class FieldRules
{
    public static TimeSpan ParsePositiveMilliseconds(int milliseconds, string path, List<ConfigurationError> errors)
    {
        if (milliseconds <= 0)
        {
            errors.Add(new ConfigurationError(path, FieldCodes.TimeoutNotPositive, "A timeout must be a positive number of milliseconds."));
        }

        return TimeSpan.FromMilliseconds(milliseconds);
    }

    public static string Required(string? value, string path, List<ConfigurationError> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(new ConfigurationError(path, FieldCodes.ValueRequired, "Value is required."));
            return string.Empty;
        }

        return value;
    }

    public static void ReportDuplicates(
        IEnumerable<string> names,
        string path,
        string code,
        string label,
        List<ConfigurationError> errors)
    {
        IEnumerable<IGrouping<string, string>> duplicates = names
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
            .Where(group => group.Count() > 1);

        foreach (IGrouping<string, string> duplicate in duplicates)
        {
            errors.Add(new ConfigurationError(
                path,
                code,
                $"Duplicate {label} '{duplicate.Key}'.",
                new Dictionary<string, object> { ["name"] = duplicate.Key }));
        }
    }
}
