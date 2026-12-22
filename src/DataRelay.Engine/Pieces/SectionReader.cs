using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Pieces;

// A piece's section read as the piece's own record of it. The file is read
// before any piece looks at its section, so what the rest of the file would
// refuse as unreadable JSON is refused here, at the section, with the rest
// of the station's problems.
public static class SectionReader
{
    // The record, or null with the section refused at its path.
    public static T? Read<T>(JsonElement section, string path, List<ConfigurationError> errors)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(errors);

        if (Peek<T>(section) is { } read)
        {
            return read;
        }

        errors.Add(Unreadable(path));
        return null;
    }

    // The record, or null when the section does not read as one, for
    // whoever reads a draft without validating it.
    public static T? Peek<T>(JsonElement section)
        where T : class
    {
        // A section left unset by code building a station holds no JSON at
        // all, and reading it would throw rather than fail.
        if (section.ValueKind == JsonValueKind.Undefined)
        {
            return null;
        }

        try
        {
            return StationConfigJson.ReadSection<T>(section);
        }
        catch (JsonException)
        {
            // The serializer's message may quote the value; the code says
            // enough, and the path says where.
            return null;
        }
    }

    // The section as the studio writes it, its keys in their case and its
    // defaults filled in; as written when it does not read.
    public static JsonElement Rewritten<T>(JsonElement section)
        where T : class =>
        Peek<T>(section) is { } read ? StationConfigJson.Section(read) : section;

    // A section that holds what its record cannot.
    private static ConfigurationError Unreadable(string path) => new(
        path,
        FieldCodes.SectionUnreadable,
        "This section cannot be read: a field is unknown or has a value of the wrong type.");
}
