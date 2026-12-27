using System.Text.Json;
using System.Text.Json.Nodes;
using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Stations;

// What differs between the station the engine runs and the file on disk,
// compared by content rather than by text: indentation, key order and the
// case a key was typed in do not count. Transactions and tags are matched by
// name, so a transaction inserted at the top shows up as one addition rather
// than as every later transaction having changed.
public static class ConfigurationDiff
{
    // A null side does not exist - a station not yet running, a file just
    // deleted - and every field of the other is listed. It stands for an
    // empty object, not an empty station, which would claim the defaults as
    // values the station once had.
    public static IReadOnlyList<ConfigurationDifference> Compare(string? online, string? offline, PieceCatalog catalog)
    {
        JsonNode? left = online is null ? new JsonObject() : Canonical(online, catalog);
        JsonNode? right = offline is null ? new JsonObject() : Canonical(offline, catalog);
        var differences = new Differences();
        Walk(left, right, null, differences);
        return differences.TooLong ? [new ConfigurationDifference("$", left?.ToJsonString(), right?.ToJsonString())] : differences.Found;
    }

    // A file that reads as a station is first written back out the way the
    // studio writes it, which settles defaults and the case of its keys; the
    // sections of its pieces are written back by each piece. One that does
    // not read is compared as whatever JSON it is.
    private static JsonNode? Canonical(string json, PieceCatalog catalog)
    {
        try
        {
            StationConfig? config = StationConfigJson.Deserialize(json);
            if (config is not null)
            {
                config = config with
                {
                    Plc = config.Plc is null ? null : PlcLinkParser.Rewritten(config.Plc, catalog),
                    Database = config.Database is null ? null : DatabaseLinkParser.Rewritten(config.Database, catalog)
                };
                return JsonNode.Parse(StationConfigJson.Serialize(config));
            }
        }
        catch (JsonException)
        {
            // Not a station at all; it is still compared, as plain JSON.
        }

        try
        {
            return JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        }
        catch (JsonException)
        {
            return JsonValue.Create(json);
        }
    }

    private static void Walk(JsonNode? online, JsonNode? offline, Place? at, Differences differences)
    {
        if (differences.TooLong)
        {
            return;
        }

        // A list one side lacks is an empty list there, so its elements are
        // told apart as in any list: a station never applied lists each of
        // its transactions by name, as one added to a running station is. An
        // empty list against none stays a difference.
        online ??= offline is JsonArray { Count: > 0 } ? new JsonArray() : null;
        offline ??= online is JsonArray { Count: > 0 } ? new JsonArray() : null;

        if (online is JsonObject left && offline is JsonObject right)
        {
            WalkPairs(left.Select(pair => (pair.Key, pair.Value)), right.Select(pair => (pair.Key, pair.Value)), key => new Place(at, at is null ? Pascal(key) : $".{Pascal(key)}"), differences);

            return;
        }

        if (online is JsonArray first && offline is JsonArray second)
        {
            if (Named(first) && Named(second))
            {
                WalkPairs(first.Select(node => (NameOf(node)!, node)), second.Select(node => (NameOf(node)!, node)), name => new Place(at, $"[{GivenName.Quoted(name)}]"), differences);
            }
            else
            {
                for (int index = 0; index < Math.Max(first.Count, second.Count); index++)
                {
                    Walk(index < first.Count ? first[index] : null, index < second.Count ? second[index] : null, new Place(at, $"[{index}]"), differences);
                }
            }

            return;
        }

        if (!JsonNode.DeepEquals(online, offline))
        {
            differences.Add(at, online, offline);
        }
    }

    // The two sides matched by name, in the order each name first appears.
    private static void WalkPairs(
        IEnumerable<(string Name, JsonNode? Node)> online,
        IEnumerable<(string Name, JsonNode? Node)> offline,
        Func<string, Place> placeOf,
        Differences differences)
    {
        ILookup<string, JsonNode?> left = online.ToLookup(each => each.Name, each => each.Node, StringComparer.OrdinalIgnoreCase);
        ILookup<string, JsonNode?> right = offline.ToLookup(each => each.Name, each => each.Node, StringComparer.OrdinalIgnoreCase);
        foreach (string name in left.Concat(right).Select(each => each.Key).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            Walk(left[name].FirstOrDefault(), right[name].FirstOrDefault(), placeOf(name), differences);
        }
    }

    private static JsonNode? Property(JsonObject node, string key)
    {
        return node.FirstOrDefault(pair => pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase)).Value;
    }

    // Matching by name only works when every element has one and no name is
    // used twice (an empty list has none to clash); otherwise position is the
    // only honest key.
    private static bool Named(JsonArray array)
    {
        List<string?> names = [.. array.Select(NameOf)];
        return names.All(name => name is not null)
            && names.Distinct(StringComparer.OrdinalIgnoreCase).Count() == names.Count;
    }

    private static string? NameOf(JsonNode? node)
    {
        return node is JsonObject item && Property(item, "name") is JsonValue value && value.TryGetValue(out string? name)
            ? name
            : null;
    }

    // Paths read the way configuration errors are written, so a difference
    // and a problem about the same field look alike. A name stands between
    // quotes, a place in a list without: a transaction called "1" is not the
    // second one.
    private static string Pascal(string key) => key.Length == 0 ? key : char.ToUpperInvariant(key[0]) + key[1..];

    // Where a node stands, written out only for one that differs.
    private sealed record Place(Place? Above, string Step)
    {
        public int Length { get; } = (Above?.Length ?? 0) + Step.Length;

        public string Written()
        {
            Stack<string> steps = new();
            for (Place? at = this; at is not null; at = at.Above)
            {
                steps.Push(at.Step);
            }

            return string.Concat(steps);
        }
    }

    // What differs, until its paths together are longer than any station's
    // could honestly be: each repeats the names above it, so a long name over
    // many small differences would take more memory than there is. The two
    // sides are then one difference, whole.
    private sealed class Differences
    {
        private const int LongestPaths = 8 * 1024 * 1024;

        private readonly List<ConfigurationDifference> _found = [];
        private long _length;

        public bool TooLong => _length > LongestPaths;

        public IReadOnlyList<ConfigurationDifference> Found => _found;

        public void Add(Place? at, JsonNode? online, JsonNode? offline)
        {
            _length += at?.Length ?? 1;
            if (!TooLong)
            {
                _found.Add(new ConfigurationDifference(at?.Written() ?? "$", online?.ToJsonString(), offline?.ToJsonString()));
            }
        }
    }
}

// Either side is null when the field exists on one side only. Values are the
// JSON as written, so a string keeps its quotes and a missing field is not
// mistaken for an empty one.
public sealed record ConfigurationDifference(string Path, string? Online, string? Offline);
