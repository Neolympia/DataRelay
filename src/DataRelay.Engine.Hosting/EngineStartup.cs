using DataRelay.Engine.Configuration;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;

namespace DataRelay.Engine.Hosting;

// Everything a host is built from: the stations that can run with the text
// each was read from, the ones that had to stay out and why, the credentials
// they name, the pieces they were read with and the protocols prepared for
// them. Created once by EnginePreparation and handed to the service collection.
public sealed record EngineStartup(
    string ConfigurationPath,
    IReadOnlyList<Station> Stations,
    IReadOnlyDictionary<string, StationSource> Sources,
    IReadOnlyList<StationLoadError> Problems,
    SealedSecrets Secrets,
    DataSeal Seal,
    PieceCatalog Catalog,
    IReadOnlyList<IPreparedProtocol> Protocols)
{
    // What the host's logs hide behind (EnginePreparation.WithAliases); until
    // set, aliases that never begin, so a host built without them logs the
    // values themselves.
    public LogAliases Aliases { get; init; } = new();
}
