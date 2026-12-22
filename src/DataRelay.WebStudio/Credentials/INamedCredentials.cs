namespace DataRelay.WebStudio.Credentials;

// The credentials the stations name, as each station's file spells it: one
// pair per station that names one, drafts included. Declared here and given
// by whoever keeps the stations, so credentials never depend on them.
public interface INamedCredentials
{
    Task<IReadOnlyList<(string Station, string Credential)>> NamedAsync(CancellationToken ct);
}
