namespace DataRelay.Engine.Validation;

// Path points at the offending field the way it appears in the configuration
// file, for example Transactions[2].Steps[1].Execute.Inputs[0].Type, so
// whoever is commissioning the line can jump straight to it.
// Code is what the page translates, one of those its maker lists (FieldCodes,
// StationCodes, ProgramCodes, SecretCodes, a piece's own); Message is the
// same thing in English for logs and for whoever calls the API directly;
// Values fill the gaps a translation leaves, always as text or numbers, never
// as an enum, which JSON would turn into a bare number. Values make equality
// by reference; errors are listed and shown, never compared.
public sealed record ConfigurationError(string Path, string Code, string Message, IReadOnlyDictionary<string, object>? Values = null)
{
    public override string ToString() => $"{Path}: {Message}";
}
