using System.Text;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;
using Microsoft.Extensions.Logging;

namespace DataRelay.Engine.Hosting;

// What a host does before it builds anything: the data key's seal, the
// protocols prepared and the stations read, with the aliases its logs hide
// behind. Every start goes through it, so no two can drift on what counts
// as a valid start; EngineSetup then registers what it hands back.
public static class EnginePreparation
{
    // What the process will run and what it had to leave out, read with the
    // catalog's pieces (EngineSetup.Catalog, or a test's own). Only a protocol can stop
    // a start, when it cannot prepare what every station of it needs: OPC UA
    // its identity, whose keys open only under a password drawn from the
    // data key, so a key that will not open stops it too.
    // Everything else is a problem with one station, which stays out and is
    // reported while the rest run, and an empty directory is simply a plant
    // with nothing configured yet. protocolsRoot holds a folder for each
    // protocol (ProtocolFolders), where it keeps its files, such as OPC UA's
    // certificates and the PLCs' it trusts; the host decides it, as it
    // decides the stations' folder, and a test passes its own so it never
    // touches the machine's real trust stores. secretsFolder is where the
    // encrypted credentials are kept; seal is the data key they and the
    // stations are kept under, from SealOf.
    public static async Task<EngineStartup> PrepareAsync(
        string configurationPath,
        ILoggerFactory bootstrapLogging,
        string protocolsRoot,
        string secretsFolder,
        DataSeal seal,
        PieceCatalog catalog,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(configurationPath);
        ArgumentNullException.ThrowIfNull(bootstrapLogging);
        ArgumentException.ThrowIfNullOrWhiteSpace(protocolsRoot);
        ArgumentException.ThrowIfNullOrWhiteSpace(secretsFolder);
        ArgumentNullException.ThrowIfNull(seal);
        ArgumentNullException.ThrowIfNull(catalog);

        // The protocols first, so a start they stop reads no station.
        IReadOnlyList<IPreparedProtocol> protocols = await PrepareProtocolsAsync(catalog, protocolsRoot, seal, bootstrapLogging, ct);
        try
        {
            StationSet set = StationSet.Load(configurationPath, seal, catalog);
            List<StationLoadError> problems = [.. set.Errors];

            // A station whose credential is missing, or set for another
            // provider, would fail at its first transaction, so it does not
            // start at all.
            var secrets = new SealedSecrets(secretsFolder, seal);
            List<Station> runnable = [];
            foreach (Station station in set.Stations)
            {
                if (!DatabaseCredential.TryConnectionOf(station.Database, secrets, catalog, out _, out ConfigurationError? problem))
                {
                    problems.Add(new StationLoadError(set.FileOf(station), problem));
                }
                else
                {
                    runnable.Add(station);
                }
            }

            return new EngineStartup(
                configurationPath,
                runnable,
                runnable.ToDictionary(station => station.Name, station => set.Sources[station.Name], StringComparer.OrdinalIgnoreCase),
                problems,
                secrets,
                seal,
                catalog,
                protocols);
        }
        catch
        {
            Dispose(protocols);
            throw;
        }
    }

    private static void Dispose(IEnumerable<IPreparedProtocol> prepared)
    {
        foreach (IPreparedProtocol each in prepared)
        {
            each.Dispose();
        }
    }

    // Every protocol of the catalog, or none: one that fails disposes what
    // the others had opened before the fault goes on.
    private static async Task<IReadOnlyList<IPreparedProtocol>> PrepareProtocolsAsync(PieceCatalog catalog, string root, DataSeal seal, ILoggerFactory logging, CancellationToken ct)
    {
        List<IPreparedProtocol> prepared = [];
        try
        {
            foreach (IPlcProtocol protocol in catalog.Protocols)
            {
                prepared.Add(await protocol.PrepareAsync(new ProtocolStart(ProtocolFolders.Of(protocol, root), new SealedPieceSecrets(seal, protocol), catalog.BridgesOf(protocol), logging), ct));
            }

            return prepared;
        }
        catch
        {
            Dispose(prepared);
            throw;
        }
    }

    // The startup with the aliases its host's logs hide behind, every name
    // its stations and their credentials carry known to them before any log
    // can quote it, those only saved included: their PLCs and databases are
    // reached too, to browse them or check a procedure. Credentials saved
    // later become known where they are saved.
    public static EngineStartup WithAliases(this EngineStartup startup, LogAliases aliases)
    {
        ArgumentNullException.ThrowIfNull(startup);
        ArgumentNullException.ThrowIfNull(aliases);
        aliases.Know(startup.Stations.Concat(Saved(startup)).SelectMany(station => PlantNames.In(station, startup.Secrets, startup.Catalog)));
        return startup with { Aliases = aliases };
    }

    private static IEnumerable<Station> Saved(EngineStartup startup)
    {
        SealedFolder files = StationFile.SealedIn(startup.ConfigurationPath, startup.Seal);
        return files.Names()
            .Select(name => files.Open(name).Value)
            .OfType<byte[]>()
            .Select(json => StationFile.Parse(Encoding.UTF8.GetString(json), startup.Catalog).Station)
            .OfType<Station>();
    }

    // keeper is what protects the key: DataSeal.KeeperOnThisSystem(), or a
    // test's own. alsoKeptIn names the folders where whoever hosts the engine
    // keeps files of its own under the same key.
    public static DataSeal SealOf(string configurationPath, string secretsFolder, IDataKeyKeeper? keeper, params string[] alsoKeptIn) =>
        new(secretsFolder, keeper, [configurationPath, StationFile.OnlineIn(configurationPath), .. alsoKeptIn]);
}
