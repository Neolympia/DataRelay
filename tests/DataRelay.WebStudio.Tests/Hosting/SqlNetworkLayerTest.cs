using System.Text.Json;
using Xunit;

namespace DataRelay.WebStudio.Tests.Hosting;

public sealed class SqlNetworkLayerTest
{
    private const string Switch = "Switch.Microsoft.Data.SqlClient.UseManagedNetworkingOnWindows";

    // The installed program reaches SQL Server through SqlClient's .NET
    // network layer and carries no part of the native SNI library: its
    // runtime configuration turns the switch on, and its dependency list names
    // no SNI package. Without the switch the program would look for a library
    // it no longer has and fail to connect on Windows; without the exclusion
    // every copy would carry a library that is not open source.
    [Fact]
    public void Program_UsesTheNetworkLayerOfDotNetAndCarriesNoNativeLibrary()
    {
        using JsonDocument runtime = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "DataRelay.runtimeconfig.json")));
        JsonElement properties = runtime.RootElement.GetProperty("runtimeOptions").GetProperty("configProperties");
        Assert.True(properties.TryGetProperty(Switch, out JsonElement value) && value.GetBoolean(), $"{Switch} is not on in the program's runtime configuration.");

        string dependencies = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "DataRelay.deps.json"));
        Assert.DoesNotContain("Microsoft.Data.SqlClient.SNI", dependencies, StringComparison.OrdinalIgnoreCase);
    }
}
