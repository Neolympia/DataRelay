using DataRelay.Contracts;

namespace DataRelay.Engine.Pieces;

// The controllers, protocols, bridges between the two, database providers,
// device probes and their bridges to the controllers compiled in, the one
// list of them: EngineSetup makes it, and whatever reads a station or a
// credential is handed it, the studio's drafts and the commands at the
// terminal included, with no engine running. A piece is chosen from it by
// name when a station is read or a credential is set, never at each run;
// from then on the station holds the piece itself.
public sealed class PieceCatalog
{
    public PieceCatalog(
        IEnumerable<IController> controllers,
        IEnumerable<IPlcProtocol> protocols,
        IEnumerable<IBridge> bridges,
        IEnumerable<IDatabaseProvider> providers,
        IEnumerable<IDeviceProbe>? probes = null,
        IEnumerable<IProbeBridge>? probeBridges = null)
    {
        ArgumentNullException.ThrowIfNull(controllers);
        ArgumentNullException.ThrowIfNull(protocols);
        ArgumentNullException.ThrowIfNull(bridges);
        ArgumentNullException.ThrowIfNull(providers);

        Controllers = [.. controllers];
        Protocols = [.. protocols];
        Bridges = [.. bridges];
        Providers = [.. providers];
        Probes = [.. probes ?? []];
        ProbeBridges = [.. probeBridges ?? []];

        // A name is a value or a key of the file, so it is never blank. A
        // file names a section whatever its case, so two sections apart only
        // by case would leave a station to whichever came first; a
        // controller's name is told apart by case, as the file writes it.
        Registration.Named(Controllers, "Controller", nameof(controllers), StringComparer.Ordinal);
        Registration.Named(Protocols, "Protocol", nameof(protocols), StringComparer.OrdinalIgnoreCase);
        Registration.Named(Providers, "Database provider", nameof(providers), StringComparer.OrdinalIgnoreCase);
        Registration.Named(Probes, "Probe", nameof(probes), StringComparer.Ordinal);

        // The "database" part holds the credential beside its section, and
        // its keys are read whatever their case: a provider of that name
        // would have its section read as the credential.
        if (Providers.FirstOrDefault(provider => provider.Name.Equals(nameof(DatabaseConfig.Credential), StringComparison.OrdinalIgnoreCase)) is { } clash)
        {
            throw new ArgumentException($"Database provider '{clash.Name}' is named as the credential beside its section.", nameof(providers));
        }

        // A protocol carrying no array element would leave no array tag a
        // station could name, and would push the highest start of an array past
        // an int.
        if (Protocols.FirstOrDefault(protocol => protocol.MostArrayElements < 1) is { } empty)
        {
            throw new ArgumentException($"Protocol '{empty.Name}' carries no element of an array.", nameof(protocols));
        }

        // One watching nothing would leave no station it could run, and an
        // interval of no time, or one listed twice, no Overclock a person
        // could tell from another.
        if (Protocols.FirstOrDefault(protocol => protocol.MostWatchedTags < 1) is { } blind)
        {
            throw new ArgumentException($"Protocol '{blind.Name}' watches no tag.", nameof(protocols));
        }

        if (Protocols.FirstOrDefault(protocol => protocol.OverclockIntervals.Any(interval => interval < 1) || protocol.OverclockIntervals.Distinct().Count() < protocol.OverclockIntervals.Count) is { } muddled)
        {
            throw new ArgumentException($"Protocol '{muddled.Name}' lists an Overclock interval that is not positive, or one twice.", nameof(protocols));
        }

        Registration.Bridged(Bridges.Select(bridge => (bridge.Protocol, bridge.Controller)), Protocols, Controllers, "over protocol", nameof(bridges));
        Registration.Bridged(ProbeBridges.Select(bridge => (bridge.Probe, bridge.Controller)), Probes, Controllers, "in probe", nameof(probeBridges));
    }

    public IReadOnlyList<IController> Controllers { get; }

    public IReadOnlyList<IPlcProtocol> Protocols { get; }

    public IReadOnlyList<IBridge> Bridges { get; }

    public IReadOnlyList<IDatabaseProvider> Providers { get; }

    public IReadOnlyList<IDeviceProbe> Probes { get; }

    public IReadOnlyList<IProbeBridge> ProbeBridges { get; }

    // Every piece, for whoever gathers what all of them share.
    public IEnumerable<IPiece> Pieces => [.. Controllers, .. Protocols, .. Providers, .. Probes];

    // The code of every warning a session may raise, its bridges' own.
    public IEnumerable<string> Warnings => Bridges.SelectMany(bridge => bridge.Warnings);

    // Null for a name no controller has: one written in a file, refused
    // where it was written.
    public IController? Controller(string? name) => Controllers.FirstOrDefault(controller => controller.Name == name);

    // The bridges a protocol is handed at the engine's start.
    public IReadOnlyList<IBridge> BridgesOf(IPlcProtocol protocol)
    {
        ArgumentNullException.ThrowIfNull(protocol);
        return [.. Bridges.Where(bridge => bridge.Protocol == protocol.Name)];
    }

    // The bridges a probe is started with.
    public IReadOnlyList<IProbeBridge> BridgesOf(IDeviceProbe probe)
    {
        ArgumentNullException.ThrowIfNull(probe);
        return [.. ProbeBridges.Where(bridge => bridge.Probe == probe.Name)];
    }

    // Whether a station may reach a PLC of this controller over this
    // protocol: only a bridge between them says how its tags travel.
    public bool Connects(IPlcProtocol protocol, IController controller)
    {
        ArgumentNullException.ThrowIfNull(protocol);
        ArgumentNullException.ThrowIfNull(controller);
        return Bridges.Any(bridge => bridge.Protocol == protocol.Name && bridge.Controller == controller.Name);
    }

    // Null for a name no provider has: one typed by a person or kept with a
    // credential set for a provider no longer compiled in. Found whatever
    // its case, as a section is, since no two providers differ by case
    // alone.
    public IDatabaseProvider? Provider(string? name) =>
        Providers.FirstOrDefault(provider => provider.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
}
