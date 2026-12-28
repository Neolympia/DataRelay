using DataRelay.WebStudio.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Xunit;

namespace DataRelay.WebStudio.Tests.Mcp;

public sealed class QuietLogsTest
{
    private const string Sdk = "ModelContextProtocol.Server.McpServer";

    // Only the MCP SDK's entries that carry an answer of the protocol, such as
    // a URL elicitation, directly or inside another exception, are dropped;
    // the SDK's other exceptions and any other category's entries are logged
    // as they were. Otherwise the filter that keeps a person sent to the page,
    // or a tool's name made up, out of the error logs could hide a real
    // failure of the server.
    [Fact]
    public void OnlyTheSdksEntriesOfAnAnswer_AreDropped()
    {
        using var captured = new CapturedLogs();
        var services = new ServiceCollection();
        services.AddLogging(logging => logging.AddProvider(captured)).AddQuietLogs();
        using ServiceProvider provider = services.BuildServiceProvider();
        ILoggerFactory factory = provider.GetRequiredService<ILoggerFactory>();
        var link = new UrlElicitationRequiredException("x", [new ElicitRequestParams { Mode = "url", ElicitationId = "a", Url = "http://localhost/", Message = "m" }]);
        var failure = new InvalidOperationException("broken");

        Error(factory, Sdk, link);
        Error(factory, Sdk, new InvalidOperationException("wrapped", link));
        Error(factory, Sdk, new McpProtocolException("Unknown tool.", McpErrorCode.InvalidParams));
        Error(factory, Sdk, failure);
        Error(factory, "DataRelay.Stations", link);

        Assert.Equal(
            [(Sdk, (Exception)failure), ("DataRelay.Stations", link)],
            captured.Entries.Select(entry => (entry.Category, entry.Exception!)));
    }

    private static void Error(ILoggerFactory factory, string category, Exception exception) =>
        factory.CreateLogger(category).Log(LogLevel.Error, default, exception.Message, exception, (message, _) => message);
}
