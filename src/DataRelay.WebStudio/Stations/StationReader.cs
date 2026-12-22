using System.Text.Json;
using DataRelay.Contracts;

namespace DataRelay.WebStudio.Stations;

// A station's text read as written, for whatever only needs a part of it: a
// draft that would not run still has a name, a PLC and a credential. Null for
// no text, or for text that is not a station at all.
public static class StationReader
{
    public static StationConfig? Read(string? text)
    {
        if (text is null)
        {
            return null;
        }

        try
        {
            return StationConfigJson.Deserialize(text);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static string? NameIn(string? text) => Read(text)?.Name;
}
