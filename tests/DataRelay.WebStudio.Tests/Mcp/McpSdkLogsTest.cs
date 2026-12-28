using DataRelay.WebStudio.Mcp;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DataRelay.WebStudio.Tests.Mcp;

public sealed class McpSdkLogsTest
{
    // With the MCP server added, the SDK's categories, the server's and the
    // transport's, never log below Error, even with the configuration at
    // Trace for them and for everything; DataRelay's own categories keep
    // Trace. Otherwise a configuration turned to Debug to look into a fault
    // writes the JSON-RPC traffic, a credential's connection string or an
    // API key with it, into the process logs, where no alias hides it; and
    // the entries above it carry words the caller chose.
    [Fact]
    public void TheSdksTraffic_IsNeverLogged()
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Logging:LogLevel:Default"] = "Trace",
            ["Logging:LogLevel:ModelContextProtocol"] = "Trace",
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddConfiguration(configuration.GetSection("Logging")).SetMinimumLevel(LogLevel.Trace).AddProvider(new EveryLevel()));
        services.AddMcp();
        using ServiceProvider provider = services.BuildServiceProvider();
        ILoggerFactory factory = provider.GetRequiredService<ILoggerFactory>();

        foreach (string category in new[] { "ModelContextProtocol.Server.StreamableHttpHandler", "ModelContextProtocol.AspNetCore.StreamableHttpHandler" })
        {
            Assert.False(factory.CreateLogger(category).IsEnabled(LogLevel.Warning));
            Assert.True(factory.CreateLogger(category).IsEnabled(LogLevel.Error));
        }

        Assert.True(factory.CreateLogger("DataRelay.Stations").IsEnabled(LogLevel.Trace));
    }
}
