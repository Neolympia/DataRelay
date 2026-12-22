using System.Text.Json;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Configuration;

// The station's "plc" part: which protocol reaches the PLC, named by its
// section, which the protocol reads, and whether that protocol speaks to the
// station's kind of controller.
public static class PlcLinkParser
{
    private static readonly LinkPart Part = new(
        "Plc",
        StationCodes.StationPlcMissing,
        sections => $"PLC connection missing: the station needs a \"plc\" part with one of these sections: {sections}.",
        StationCodes.StationPlcMany,
        count => $"The \"plc\" part holds {count} sections; a station reaches its PLC by one.",
        StationCodes.StationPlcUnknown,
        written => $"'{written}' is not a protocol DataRelay can reach a PLC with yet.");

    // The protocol and its connection, or null with the reasons in errors. A
    // controller that is null was itself refused, so no pair is checked; a
    // bridge of the catalog says which pairs exist.
    public static (IPlcProtocol Protocol, PlcConnection Connection)? Parse(
        IReadOnlyDictionary<string, JsonElement>? plc,
        IController? controller,
        PieceCatalog catalog,
        List<ConfigurationError> errors)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        if (LinkSection.Pick(plc, catalog.Protocols, Part, errors) is not var (protocol, section, path))
        {
            return null;
        }

        PlcConnection? connection = LinkSection.Read(protocol, section, path, errors);

        if (controller is not null && !catalog.Connects(protocol, controller))
        {
            errors.Add(new ConfigurationError(
                path,
                StationCodes.StationPlcUnsupported,
                $"DataRelay cannot reach a {controller.Name} PLC over {protocol.Title} yet.",
                new Dictionary<string, object> { ["controller"] = controller.Name, ["protocol"] = protocol.Label }));
            return null;
        }

        return connection is null ? null : (protocol, connection);
    }

    // The protocol the part's one section names, whatever the section holds;
    // null when the part names none, or more than one.
    public static IPlcProtocol? ProtocolOf(IReadOnlyDictionary<string, JsonElement>? plc, PieceCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        return LinkSection.Find(plc, catalog.Protocols, Part)?.Piece;
    }

    // The PLC's address as the file writes it, valid or not, for a list of
    // stations that shows drafts too.
    public static string? AddressWritten(IReadOnlyDictionary<string, JsonElement>? plc, PieceCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        return LinkSection.Find(plc, catalog.Protocols, Part) is var (protocol, section, _)
            ? protocol.AddressWritten(section)
            : null;
    }

    // The machine that address names; null when it names none.
    public static string? HostWritten(IReadOnlyDictionary<string, JsonElement>? plc, PieceCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        return LinkSection.Find(plc, catalog.Protocols, Part) is var (protocol, section, _)
            ? protocol.HostWritten(section)
            : null;
    }

    // The part with the address a person typed made the one the file holds,
    // by the protocol whose section it is.
    public static IReadOnlyDictionary<string, JsonElement> Completed(IReadOnlyDictionary<string, JsonElement> plc, PieceCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        return LinkSection.Each(plc, catalog.Protocols, (protocol, section) => protocol.Completed(section));
    }

    // Where validation names the protocol's section, and a field of it, so
    // that the page names a problem by the words its form shows.
    public static string SectionPath(IPlcProtocol protocol) => LinkSection.PathOf(Part, protocol);

    // What a new station's section holds in each of the protocol's fields,
    // as the protocol advises; null for a field it leaves out.
    public static IReadOnlyDictionary<string, string?> Advised(IPlcProtocol protocol)
    {
        ArgumentNullException.ThrowIfNull(protocol);

        JsonElement section = protocol.NewSection(string.Empty);
        return protocol.Fields.ToDictionary(
            field => field.Key,
            field => section.TryGetProperty(field.Key, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null);
    }

    public static string FieldPath(IPlcProtocol protocol, SectionField field)
    {
        ArgumentNullException.ThrowIfNull(field);

        return field.PathIn(SectionPath(protocol));
    }

    // The part as the studio writes it, for comparing two files by what they
    // say.
    public static IReadOnlyDictionary<string, JsonElement> Rewritten(IReadOnlyDictionary<string, JsonElement> plc, PieceCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        return LinkSection.Rewritten(plc, catalog.Protocols);
    }
}
