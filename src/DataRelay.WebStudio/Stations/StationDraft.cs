using System.Text.Json;
using System.Text.Json.Nodes;
using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;

namespace DataRelay.WebStudio.Stations;

// A new station starts as a draft holding only what the person gave: its
// name, its controller and where its PLC is, in the section of the first
// protocol that speaks to that controller, which sets the rest of its section
// as it advises, save the fields the person chose; the database is the first
// provider's, with no credential. The credential, the timeouts and the
// transactions are left for the editor to ask for, and show up as the
// draft's problems until then.
internal static class StationDraft
{
    public static StationConfig New(string name, string? controller, string? endpoint, IReadOnlyDictionary<string, string?>? fields, PieceCatalog catalog) => new(
        name,
        string.IsNullOrWhiteSpace(controller) ? null : controller.Trim(),
        Plc(controller, endpoint?.Trim() ?? string.Empty, fields ?? new Dictionary<string, string?>(), catalog),
        Database(catalog),
        Timeouts: null,
        []);

    // A field chosen is one of the protocol's, and one of its choices when it
    // offers some: a draft is never made with a value nobody could have
    // picked. Null when every one is.
    public static EditOutcome? Refused(string? controller, IReadOnlyDictionary<string, string?>? fields, PieceCatalog catalog)
    {
        IPlcProtocol protocol = Protocol(controller, catalog);
        foreach ((string key, string? value) in fields ?? new Dictionary<string, string?>())
        {
            if (protocol.Fields.FirstOrDefault(field => field.Key == key) is not { } field)
            {
                return EditOutcome.Of(
                    EditStatus.Rejected,
                    PlcLinkParser.SectionPath(protocol),
                    StationErrorCodes.FieldUnknown,
                    $"The PLC's protocol has no field '{key}'.",
                    new Dictionary<string, object> { ["field"] = key });
            }

            if (field.Choices.Count > 0 && !field.Choices.Contains(value ?? string.Empty))
            {
                return EditOutcome.Of(
                    EditStatus.Rejected,
                    PlcLinkParser.FieldPath(protocol, field),
                    StationErrorCodes.ChoiceUnknown,
                    $"'{value}' is not one of this field's choices.",
                    new Dictionary<string, object> { ["value"] = value ?? string.Empty });
            }
        }

        return null;
    }

    // With a controller no protocol speaks to, or none at all, the first
    // protocol still holds the address, and the draft says what is wrong. The
    // studio runs with the catalog EngineSetup makes, which lists a protocol
    // and a provider at least.
    private static IPlcProtocol Protocol(string? controller, PieceCatalog catalog) =>
        catalog.Controller(controller?.Trim()) is { } known
            ? catalog.Protocols.FirstOrDefault(candidate => catalog.Connects(candidate, known)) ?? catalog.Protocols[0]
            : catalog.Protocols[0];

    private static Dictionary<string, JsonElement> Plc(string? controller, string address, IReadOnlyDictionary<string, string?> fields, PieceCatalog catalog)
    {
        IPlcProtocol protocol = Protocol(controller, catalog);
        JsonElement section = protocol.NewSection(address);
        if (fields.Count > 0)
        {
            JsonObject chosen = JsonNode.Parse(section.GetRawText())!.AsObject();
            foreach ((string key, string? value) in fields)
            {
                chosen[key] = value;
            }

            section = JsonSerializer.SerializeToElement(chosen);
        }

        return new() { [protocol.Name] = section };
    }

    private static DatabaseConfig Database(PieceCatalog catalog) =>
        new(Credential: null) { Sections = new() { [catalog.Providers[0].Name] = catalog.Providers[0].NewSection() } };
}
