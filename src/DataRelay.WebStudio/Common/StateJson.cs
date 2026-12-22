using System.Text.Json;
using System.Text.Json.Serialization;

namespace DataRelay.WebStudio.Common;

// The wire contract with the dashboard, in one place because the REST
// endpoint and the live channel have to agree on it exactly: the page parses
// whatever arrives without caring which of the two sent it.
public static class StateJson
{
    // Enums travel as their names. A dashboard should not have to know that
    // status 2 means connected, and neither should anyone else reading the
    // API; renaming one on the server then breaks the page's build instead of
    // quietly painting the wrong colour.
    public static void Configure(JsonSerializerOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        options.Converters.Add(new JsonStringEnumConverter());
    }
}
