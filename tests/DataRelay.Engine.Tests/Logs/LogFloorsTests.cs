using DataRelay.Engine.Logs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DataRelay.Engine.Tests.Logs;

public sealed class LogFloorsTests
{
    private const string Library = "Library.Transport.Channel";

    // A category under a floor never logs below it, whatever the
    // configuration asks: generally, for one provider, for a category longer
    // than the floor's own, written in other case or matched by a wildcard,
    // or through the minimum level alone; the other categories keep what
    // they are given. Tried with a floor at Information on "Library".
    // Otherwise a configuration turned to Debug to look into a fault lets a
    // library write, into the process logs, a secret or a plant's name that
    // no alias hides.
    [Theory]
    [InlineData("Logging:LogLevel:Default")]
    [InlineData("Logging:LogLevel:Library")]
    [InlineData("Logging:LogLevel:Library.Transport")]
    [InlineData("Logging:EveryLevel:LogLevel:Default")]
    [InlineData("Logging:EveryLevel:LogLevel:Library.Transport")]
    [InlineData("Logging:LogLevel:library.transport.channel")]
    [InlineData("Logging:LogLevel:*Channel")]
    [InlineData(null)]
    public void AFloor_HoldsWhateverTheConfiguration(string? setting)
    {
        var values = new Dictionary<string, string?> { ["Logging:LogLevel:DataRelay"] = "Trace" };
        if (setting is not null)
        {
            values[setting] = "Trace";
        }

        using ServiceProvider provider = Logging(values, logging => logging.SetMinimumLevel(LogLevel.Trace).Services.AddLogFloor("Library", LogLevel.Information));
        ILoggerFactory factory = provider.GetRequiredService<ILoggerFactory>();

        Assert.False(factory.CreateLogger(Library).IsEnabled(LogLevel.Debug));
        Assert.True(factory.CreateLogger(Library).IsEnabled(LogLevel.Information));
        Assert.True(factory.CreateLogger("DataRelay.Stations").IsEnabled(LogLevel.Trace));
    }

    // The longest floor that matches a category decides, whichever was added
    // first; tried with "Library" at Warning and "Library.Transport" at
    // Critical, and the reverse for a third category. A protocol quietens its
    // transport further than the rest of its library, and the order its
    // floors come in must not undo it.
    [Fact]
    public void TheLongestFloor_Decides()
    {
        using ServiceProvider provider = Logging([], logging => logging
            .SetMinimumLevel(LogLevel.Trace)
            .Services.AddLogFloor("Library.Transport", LogLevel.Critical)
            .AddLogFloor("Library", LogLevel.Warning)
            .AddLogFloor("Other", LogLevel.Error)
            .AddLogFloor("Other.Quiet", LogLevel.Information));
        ILoggerFactory factory = provider.GetRequiredService<ILoggerFactory>();

        Assert.False(factory.CreateLogger(Library).IsEnabled(LogLevel.Error));
        Assert.True(factory.CreateLogger(Library).IsEnabled(LogLevel.Critical));
        Assert.False(factory.CreateLogger("Library.Session").IsEnabled(LogLevel.Information));
        Assert.True(factory.CreateLogger("Library.Session").IsEnabled(LogLevel.Warning));
        Assert.True(factory.CreateLogger("Other.Quiet").IsEnabled(LogLevel.Information));
    }

    // A floor only raises: a stricter setting for its category still holds,
    // by a level or by a provider's filter. Otherwise the floor would bring
    // the library's entries into a log the configuration kept them out of,
    // as the Windows event log, which a web application's defaults limit to
    // warnings.
    [Theory]
    [InlineData("Logging:LogLevel:Library", "None", false)]
    [InlineData("Logging:LogLevel:Default", "Warning", false)]
    [InlineData("Logging:LogLevel:Default", "Trace", true)]
    public void AStricterSetting_StillHolds(string setting, string level, bool warningsOnly)
    {
        using ServiceProvider provider = Logging(
            new Dictionary<string, string?> { [setting] = level },
            logging =>
            {
                logging.Services.AddLogFloor("Library", LogLevel.Information);
                if (warningsOnly)
                {
                    logging.AddFilter<EveryLevel>(each => each >= LogLevel.Warning);
                }
            });

        Assert.False(provider.GetRequiredService<ILoggerFactory>().CreateLogger(Library).IsEnabled(LogLevel.Information));
    }

    private static ServiceProvider Logging(Dictionary<string, string?> values, Action<ILoggingBuilder> more)
    {
        IConfiguration configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddLogging(logging =>
        {
            logging.AddConfiguration(configuration.GetSection("Logging")).AddProvider(new EveryLevel());
            more(logging);
        });
        return services.BuildServiceProvider();
    }
}
