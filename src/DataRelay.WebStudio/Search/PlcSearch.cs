using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Net.NetworkInformation;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Search;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Stations;

namespace DataRelay.WebStudio.Search;

// The engine's search of devices as the studio offers it, for the route and
// for its MCP tool alike: what a person asks is checked, the audit log holds
// a search before its first packet goes out, and a device a station already
// reaches is told by the stations as they are now.
public sealed class PlcSearch(DeviceSearch search, StationHosts stations, PieceCatalog catalog, AuditLog audit)
{
    public async Task<Reply> ReadAsync(CancellationToken ct) => Reply.Ok(new { search = await CurrentAsync(ct) });

    // Began says whether this request began the search: one already running
    // is everybody's, and goes on where it was asked to go.
    public async Task<Reply> StartAsync(
        IReadOnlyList<SearchEndpoints.AskedRange>? ranges,
        IReadOnlyDictionary<string, Dictionary<string, string?>?>? fields,
        AuditActor by,
        CancellationToken ct)
    {
        if (!TryRead(ranges ?? [], fields, out SearchRequest? request, out Refusal? refusal))
        {
            return Reply.No(refusal, StatusCodes.Status400BadRequest);
        }

        // What was typed for the probes stays out of the log: it may be a
        // password.
        bool began = await search.StartAsync(request, places =>
            audit.RecordAsync(new AuditRecord(AuditAction.DeviceSearchStarted, by, Detail: string.Join("; ", places.Select(Place))), ct));
        return Reply.Ok(new { began });
    }

    // For everybody; the answer is the search as it ended.
    public async Task<Reply> StopAsync(CancellationToken ct)
    {
        await search.StopAsync();
        return await ReadAsync(ct);
    }

    private static string Place(SearchPlace place) => place.Interface is { } card ? $"{place.Name} ({card})" : place.Name;

    private bool TryRead(
        IReadOnlyList<SearchEndpoints.AskedRange> asked,
        IReadOnlyDictionary<string, Dictionary<string, string?>?>? fields,
        [NotNullWhen(true)] out SearchRequest? request,
        [NotNullWhen(false)] out Refusal? refusal)
    {
        request = null;
        refusal = null;
        if (asked.Count > SearchRequest.MostRanges)
        {
            refusal = new Refusal(
                "search.tooManyRanges",
                string.Create(CultureInfo.InvariantCulture, $"A search takes at most {SearchRequest.MostRanges} ranges."),
                new Dictionary<string, object> { ["max"] = SearchRequest.MostRanges });
            return false;
        }

        List<SearchRange> ranges = [];
        foreach (SearchEndpoints.AskedRange? range in asked)
        {
            if (!SearchRange.TryRead(range?.First, range?.Last, out SearchRange? read, out SearchRangeFault fault))
            {
                refusal = Refused(fault, range?.First ?? string.Empty, range?.Last ?? string.Empty);
                return false;
            }

            ranges.Add(read);
        }

        Dictionary<string, IReadOnlyDictionary<string, string>> typed = [];
        foreach ((string probe, Dictionary<string, string?>? values) in fields ?? new Dictionary<string, Dictionary<string, string?>?>())
        {
            IDeviceProbe? known = catalog.Probes.FirstOrDefault(each => each.Name == probe);
            Dictionary<string, string> kept = [];
            foreach ((string key, string? value) in values ?? [])
            {
                if (known?.Fields.Any(field => field.Key == key) != true)
                {
                    refusal = new Refusal(
                        "search.fieldUnknown",
                        $"No probe asks for '{probe}.{key}'.",
                        new Dictionary<string, object> { ["field"] = $"{probe}.{key}" });
                    return false;
                }

                // Left empty, the probe reads it as not typed.
                if (!string.IsNullOrEmpty(value))
                {
                    kept[key] = value;
                }
            }

            if (kept.Count > 0)
            {
                typed[probe] = kept;
            }
        }

        request = new SearchRequest(ranges, typed);
        return true;
    }

    private static Refusal Refused(SearchRangeFault fault, string first, string last)
    {
        Dictionary<string, object> values = new() { ["first"] = first, ["last"] = last, ["max"] = SearchRange.MostAddresses };
        return fault switch
        {
            SearchRangeFault.Backwards => new Refusal("search.rangeBackwards", $"The last address, {last}, comes before the first, {first}.", values),
            SearchRangeFault.TooLong => new Refusal(
                "search.rangeTooLong",
                string.Create(CultureInfo.InvariantCulture, $"From {first} to {last} there are more than {SearchRange.MostAddresses:N0} addresses."),
                values),
            _ => new Refusal("search.rangeNotAddresses", $"'{first}' and '{last}' are not both IPv4 addresses a device can have, written in full.", values)
        };
    }

    private async Task<object?> CurrentAsync(CancellationToken ct) =>
        await search.ReadAsync(await stations.ListAsync(ct)) is not { } status ? null : new
        {
            state = status.State,
            started = status.Started,
            ended = status.Ended,
            sources = status.Sources.Select(source => new
            {
                kind = source.Kind,
                name = source.Name,
                @interface = source.Interface,
                done = source.Done,
                total = source.Total,
                found = source.Found,
                obstacle = source.Obstacle is { } obstacle ? new { code = obstacle.Code, label = obstacle.Label, message = obstacle.Reason } : null
            }),
            trying = status.Trying is { } trying ? new { address = trying.Address.ToString(), piece = trying.Piece } : null,
            devices = status.Devices.Select(Device),
            leftOut = status.LeftOut
        };

    private static object Device(SearchedDevice found) => new
    {
        controller = found.Device.Controller,
        model = found.Device.Model,
        orderNumber = found.Device.OrderNumber,
        firmware = found.Device.Firmware,
        name = found.Device.Name,
        address = found.Device.Address?.ToString(),
        otherAddresses = found.OtherAddresses.Select(address => address.ToString()),
        mac = found.Device.Mac is { } mac ? Written(mac) : null,
        neighbourOf = found.Device.NeighbourOf,
        neighbourPort = found.Device.NeighbourPort,
        probes = found.Probes,
        answers = found.Answers.Select(answer => Answered(answer.Protocol, answer.Address.ToString(), answer.Answer)),
        state = found.State,
        station = found.Station
    };

    // A server's answer at an address, as a device's and a typed address's
    // answers both show it.
    internal static object Answered(string protocol, string address, KnockAnswer answer) =>
        new { protocol, address, port = answer.Port, offered = answer.Offered };

    private static string Written(PhysicalAddress mac) => string.Join(':', mac.GetAddressBytes().Select(each => each.ToString("X2", CultureInfo.InvariantCulture)));
}
