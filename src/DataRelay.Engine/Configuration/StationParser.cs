using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Programs.Reading;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Configuration;

// Turns the permissive configuration DTOs into a model that cannot represent an
// invalid station. It goes on past a problem, as far as an ErrorList lists
// them, instead of stopping at the first: commissioning a line goes a lot
// faster when the whole list arrives at once rather than one error per
// restart.
public static class StationParser
{
    public const int DefaultMaxConcurrentExecutions = 4;

    private const int LongestName = 128;

    // Stands in for station timeouts that are themselves wrong, only so the
    // transactions can still be checked and their problems listed with the
    // rest; a station in that state never runs.
    private static readonly PhaseTimeouts Placeholder = new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));

    public static StationParseResult Parse(StationConfig config, PieceCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(catalog);

        ErrorList errors = [];

        (IController? controller, PlcLink? link) = ReadLink(config, catalog, errors);
        DatabaseLink? database = DatabaseLinkParser.Parse(config.Database, catalog, errors);

        // The section names its provider even when what it holds is wrong;
        // only a part that names none leaves the types of the procedures'
        // parameters unread. The transactions are still checked without them,
        // unlike without a controller: a station's PLC side is often drafted
        // before its database is, and its mistakes should show meanwhile.
        ParameterRules parameters = DatabaseLinkParser.ProviderOf(config.Database, catalog) is { } provider
            ? ParameterRules.Of(provider.Types)
            : ParameterRules.Unread;
        PhaseTimeouts? timeouts = ParseTimeouts(config.Timeouts, nameof(config.Timeouts), errors);

        // The protocol the "plc" part names, even when its section is wrong,
        // as the provider gives the parameters' types. The tags it watches
        // bound the transactions, each watching at least one. Without a
        // protocol the bound is unread, and the part's own error says why.
        IPlcProtocol? protocol = PlcLinkParser.ProtocolOf(config.Plc, catalog);

        // A transaction has one run in flight at most, so more runs at once
        // than the protocol's bound would never be used.
        int concurrency = config.MaxConcurrentExecutions ?? DefaultMaxConcurrentExecutions;
        if (concurrency < 1)
        {
            errors.Add(new ConfigurationError(nameof(config.MaxConcurrentExecutions), StationCodes.StationConcurrencyBelowOne, "Must be at least 1."));
        }
        else if (protocol is not null && concurrency > protocol.MostWatchedTags)
        {
            errors.Add(new ConfigurationError(
                nameof(config.MaxConcurrentExecutions),
                StationCodes.StationConcurrencyRange,
                $"Must be between 1 and {protocol.MostWatchedTags}.",
                new Dictionary<string, object> { ["max"] = protocol.MostWatchedTags }));
        }

        List<TransactionProgram> transactions = [];
        ErrorList warnings = [];
        if (config.Transactions is null || config.Transactions.Count == 0)
        {
            errors.Add(new ConfigurationError("Transactions", StationCodes.StationNoTransactions, "A station needs at least one transaction."));
        }
        // The controller decides how every tag reads: without one the
        // transactions cannot be checked, unlike with wrong timeouts, which a
        // placeholder can stand in for; the controller's own error says why.
        else if (controller is not null)
        {
            PlcRules tags = new PlcRules(controller, protocol?.MostArrayElements, protocol?.OverclockIntervals);
            FieldRules.ReportDuplicates(
                config.Transactions.Select(transaction => transaction?.Name ?? string.Empty),
                "Transactions",
                StationCodes.DuplicateTransactionName,
                "transaction name",
                errors);

            for (int i = 0; i < config.Transactions.Count && !errors.Full; i++)
            {
                if (config.Transactions[i] is not { } transaction)
                {
                    errors.Add(new ConfigurationError($"Transactions[{i}]", StationCodes.StationTransactionMissing, "Transaction is missing."));
                    continue;
                }

                // A transaction's own timeouts are per block; the station's
                // are the defaults its blocks fall back to.
                ProgramParseResult program = ProgramParser.Parse(transaction, tags, parameters, timeouts ?? Placeholder, $"Transactions[{i}]");
                errors.AddRange(program.Errors);
                warnings.AddRange(program.Warnings);
                if (program.Succeeded)
                {
                    transactions.Add(program.Program);
                }
            }

            // Each condition watches its own tags, even one another condition
            // watches too. Only the transactions that parsed are counted: a
            // station with others wrong is refused already.
            int watched = transactions.Sum(transaction => transaction.Start.Tags().Count);
            if (protocol is not null && watched > protocol.MostWatchedTags)
            {
                errors.Add(new ConfigurationError(
                    "Transactions",
                    StationCodes.StationTooManyWatchedTags,
                    $"The start conditions of a station watch at most {protocol.MostWatchedTags} tags in total; this station watches {watched}.",
                    new Dictionary<string, object> { ["max"] = protocol.MostWatchedTags, ["count"] = watched }));
            }
        }

        if (errors.Total > 0)
        {
            return new StationParseResult(null, [.. errors], [.. warnings]);
        }

        return new StationParseResult(
            new Station(link!, database!, timeouts!, transactions, concurrency),
            [],
            [.. warnings]);
    }

    private static PhaseTimeouts? ParseTimeouts(PhaseTimeoutsConfig? timeouts, string path, ErrorList errors)
    {
        if (timeouts is null)
        {
            errors.Add(new ConfigurationError(path, StationCodes.StationTimeoutsMissing, "Phase timeouts are missing."));
            return null;
        }

        int before = errors.Total;

        TimeSpan read = FieldRules.ParsePositiveMilliseconds(timeouts.ReadMs, $"{path}.ReadMs", errors);
        TimeSpan execute = FieldRules.ParsePositiveMilliseconds(timeouts.ExecuteMs, $"{path}.ExecuteMs", errors);
        TimeSpan write = FieldRules.ParsePositiveMilliseconds(timeouts.WriteMs, $"{path}.WriteMs", errors);

        return errors.Total > before ? null : new PhaseTimeouts(read, execute, write);
    }

    // The station's link to its PLC when its name, its controller and its
    // "plc" section pass the rules Parse applies to them, whatever the rest of
    // the file holds.
    public static PlcLink? ParsePlcLink(StationConfig config, PieceCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(catalog);

        return ReadLink(config, catalog, []).Link;
    }

    // The parts of a station its PLC link is made of, read once for both the
    // station and the link alone: the controller, which the transactions are
    // read by even when the rest is wrong, and the link, given only when none
    // of its parts was refused. Every part is read, so each refusal is told.
    private static (IController? Controller, PlcLink? Link) ReadLink(StationConfig config, PieceCatalog catalog, ErrorList errors)
    {
        string name = ParseName(config.Name, errors);
        IController? controller = ParseController(config.Controller, catalog, errors);
        (IPlcProtocol Protocol, PlcConnection Connection)? plc = PlcLinkParser.Parse(config.Plc, controller, catalog, errors);
        return (controller, name.Length > 0 && controller is not null && plc is var (protocol, connection)
            ? new PlcLink(name, controller, protocol, connection)
            : null);
    }

    // Empty for a name that was refused. What takes a running station off is
    // asked at an address that holds its name, where "." and ".." never arrive,
    // a slash already written as %2F reads as a plain one, and a name too long
    // is refused by the web server: the station could run and not be stopped.
    private static string ParseName(string? name, ErrorList errors)
    {
        string written = FieldRules.Required(name, nameof(StationConfig.Name), errors);
        if (written.Length > LongestName)
        {
            errors.Add(new ConfigurationError(
                nameof(StationConfig.Name),
                StationCodes.StationNameTooLong,
                $"A station's name has at most {LongestName} characters.",
                new Dictionary<string, object> { ["max"] = LongestName }));
            return string.Empty;
        }

        if (written is not ("." or "..") && !written.Contains("%2F", StringComparison.OrdinalIgnoreCase))
        {
            return written;
        }

        errors.Add(new ConfigurationError(nameof(StationConfig.Name), StationCodes.StationNameIsDots, "A station cannot be named '.' or '..', nor have %2F in its name."));
        return string.Empty;
    }

    private static IController? ParseController(string? controller, PieceCatalog catalog, ErrorList errors)
    {
        string written = FieldRules.Required(controller, nameof(StationConfig.Controller), errors);
        if (written.Length == 0)
        {
            return null;
        }

        IController? known = catalog.Controller(written);
        if (known is null)
        {
            errors.Add(new ConfigurationError(
                nameof(StationConfig.Controller),
                StationCodes.StationControllerUnknown,
                $"'{written}' is not a controller DataRelay can work with yet.",
                new Dictionary<string, object> { ["text"] = written }));
        }

        return known;
    }
}
