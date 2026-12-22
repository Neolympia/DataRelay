using System.Text.Json.Nodes;
using CsCheck;

namespace DataRelay.Testing;

// JSON as people and broken disks leave it, from a seed DataRelay wrote: a few
// random edits at a time (a field removed, renamed or set to a value of the
// wrong kind or at an extreme, an element copied many times, a value turned
// into its text), and now and then the text cut short.
public static class JsonFuzz
{
    // Values of every kind, each at an edge.
    private static readonly Func<JsonNode?>[] Common =
    [
        () => null,
        () => true,
        () => 0,
        () => -1,
        () => 2_147_483_648L,
        () => long.MinValue,
        () => ulong.MaxValue,
        () => 1e308,
        () => -0.5,
        () => "",
        () => " ",
        () => new string('x', 300),
        () => "\u0000",
        () => "é漢😀",
        () => "NaN",
        () => "-1",
        () => "true",
        () => new JsonArray(),
        () => new JsonObject(),
        () => new JsonArray(new JsonArray(new JsonArray())),
    ];

    // 300 copies go past the limits a reader keeps on its lists, but are not
    // made again inside a text already that large, where they would multiply
    // into minutes of parsing.
    private const int CopyLimit = 20_000;

    // The seeds' texts edited, with the values of their own domain (an
    // address, a duration) beside the common ones.
    public static Gen<string> Edited(IReadOnlyList<string> seeds, params Func<JsonNode?>[] own)
    {
        Func<JsonNode?>[] replacements = [.. Common, .. own];
        return Gen.Select(
            Gen.Int[0, seeds.Count - 1],
            Gen.Select(Gen.UInt, Gen.Int[0, 4], Gen.Int[0, replacements.Length - 1]).Array[1, 6],
            Gen.Frequency((4, Gen.Const(-1)), (1, Gen.Int[0, 10_000])),
            (seed, edits, cut) => Edit(seeds[seed], edits, cut, replacements));
    }

    private static string Edit(string seed, (uint Pick, int Edit, int Value)[] edits, int cut, Func<JsonNode?>[] replacements)
    {
        JsonNode root = JsonNode.Parse(seed)!;
        foreach ((uint pick, int edit, int value) in edits)
        {
            List<JsonNode> nodes = [];
            Collect(root, nodes);
            if (nodes.Count == 0)
            {
                break;
            }

            JsonNode node = nodes[(int)(pick % (uint)nodes.Count)];
            Apply(node, edit, replacements[value], nodes.Count);
        }

        string text = root.ToJsonString();
        return cut >= 0 ? text[..Math.Min(cut, text.Length)] : text;
    }

    // Every node below the root, the null ones aside: a null has no node to
    // stand on, and its place is reached through its parent anyway.
    private static void Collect(JsonNode node, List<JsonNode> nodes)
    {
        IEnumerable<JsonNode?> children = node switch
        {
            JsonObject json => json.Select(property => property.Value),
            JsonArray array => array,
            _ => [],
        };

        foreach (JsonNode? child in children)
        {
            if (child is not null)
            {
                nodes.Add(child);
                Collect(child, nodes);
            }
        }
    }

    private static void Apply(JsonNode node, int edit, Func<JsonNode?> replacement, int size)
    {
        JsonNode parent = node.Parent!;
        switch (edit)
        {
            case 0 when parent is JsonObject json:
                json.Remove(node.GetPropertyName());
                break;
            case 0 when parent is JsonArray array:
                array.RemoveAt(node.GetElementIndex());
                break;
            case 1:
                Set(parent, node, replacement());
                break;
            case 2 when parent is JsonArray array && size < CopyLimit:
                int index = node.GetElementIndex();
                for (int copy = 0; copy < 300; copy++)
                {
                    array.Insert(index, node.DeepClone());
                }

                break;
            case 3 when parent is JsonObject json:
                string name = node.GetPropertyName();
                json.Remove(name);
                json[name.ToUpperInvariant()] = node;
                break;
            case 4 when node is JsonValue:
                Set(parent, node, node.ToJsonString());
                break;
        }
    }

    private static void Set(JsonNode parent, JsonNode node, JsonNode? value)
    {
        if (parent is JsonObject json)
        {
            json[node.GetPropertyName()] = value;
        }
        else if (parent is JsonArray array)
        {
            array[node.GetElementIndex()] = value;
        }
    }
}
