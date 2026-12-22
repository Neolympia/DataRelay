using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace DataRelay.Engine.Logs;

// The lowest level a category of the logs is written at, whatever the
// configuration asks: a library that writes, below some level, names or
// secrets the aliases do not know, or narrates what DataRelay already
// reports in one line. A floor matches a category as a filter does, by its
// start ignoring case, and the longest that matches decides.
//
// A level alone cannot promise it: a rule of the configuration may be
// written for a longer category, for one provider, in other case or with a
// wildcard, and still be the one chosen. So every rule carries a guard that
// refuses what lies below the category's floor, and a guarded rule at the
// minimum level stands first, the least specific of all, so it is chosen
// exactly where no rule would be and the minimum level alone would decide.
// A floor only raises: a stricter setting still holds.
public static class LogFloors
{
    public static IServiceCollection AddLogFloor(this IServiceCollection services, string category, LogLevel level)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        services.AddSingleton(new LogFloor(category, level));
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IPostConfigureOptions<LoggerFilterOptions>, Guard>());
        return services;
    }

    private sealed record LogFloor(string Category, LogLevel Level);

    private sealed class Guard(IEnumerable<LogFloor> floors) : IPostConfigureOptions<LoggerFilterOptions>
    {
        private readonly LogFloor[] _floors = [.. floors.OrderByDescending(floor => floor.Category.Length)];

        public void PostConfigure(string? name, LoggerFilterOptions options)
        {
            for (int i = 0; i < options.Rules.Count; i++)
            {
                LoggerFilterRule rule = options.Rules[i];
                options.Rules[i] = new LoggerFilterRule(rule.ProviderName, rule.CategoryName, rule.LogLevel, Guarded(rule.Filter));
            }

            options.Rules.Insert(0, new LoggerFilterRule(null, null, options.MinLevel, Guarded(null)));
        }

        private Func<string?, string?, LogLevel, bool> Guarded(Func<string?, string?, LogLevel, bool>? filter) =>
            (provider, category, level) => level >= FloorOf(category) && (filter?.Invoke(provider, category, level) ?? true);

        private LogLevel FloorOf(string? category) =>
            category is null
                ? LogLevel.Trace
                : _floors.FirstOrDefault(floor => category.StartsWith(floor.Category, StringComparison.OrdinalIgnoreCase))?.Level ?? LogLevel.Trace;
    }
}
