using System.Collections;
using System.Reflection;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using DataRelay.Contracts;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

public sealed partial class FieldLabelsTest
{
    // Every field the contracts give the station file has a label on the
    // page, every list also a word for one of its items, and the page labels
    // nothing the contracts do not have. Risk: a finding or a difference
    // about a field shown by its name in the file, in English, to a reader of
    // another language, or a label left behind for a field that no longer
    // exists. What holds a part's sections as they come, and an attribute
    // that marks a field, are no field of their own; a piece's section and
    // its fields are named by the piece through the catalog, so they are not
    // the page's to list.
    [Fact]
    public void EveryFieldOfTheStationFileHasItsLabel_AndNoLabelLacksItsField()
    {
        PropertyInfo[] properties = [.. typeof(StationConfig).Assembly.GetExportedTypes()
            .Where(type => type.IsClass && !type.IsSubclassOf(typeof(Attribute)))
            .SelectMany(type => type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            .Where(property => property.GetCustomAttribute<JsonExtensionDataAttribute>() is null)];
        string[] fields = [.. properties.Select(property => property.Name).Distinct().Order(StringComparer.Ordinal)];
        string[] lists = [.. properties
            .Where(property => property.PropertyType != typeof(string) && typeof(IEnumerable).IsAssignableFrom(property.PropertyType) && !IsPart(property.PropertyType))
            .Select(property => property.Name)
            .Distinct()
            .Order(StringComparer.Ordinal)];

        string page = File.ReadAllText(Path.Combine(Repository.Root(), "src", "DataRelay.WebStudio", "web", "src", "fieldPath.ts"));

        Assert.NotEmpty(lists);
        Assert.Equal(fields, Labels(page, "fieldLabels"));
        Assert.Equal(lists, Labels(page, "itemLabels"));
    }

    // A part made of a piece's section is no list of items.
    private static bool IsPart(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>);

    private static string[] Labels(string page, string table)
    {
        Match block = Regex.Match(page, $"\\bconst {table} = \\{{(?<body>[^}}]*)\\}}", RegexOptions.Singleline);
        Assert.True(block.Success, $"{table} not found in fieldPath.ts");
        return [.. Key().Matches(block.Groups["body"].Value).Select(match => match.Groups["name"].Value).Order(StringComparer.Ordinal)];
    }

    [GeneratedRegex("^\\s*(?<name>[A-Za-z]+):", RegexOptions.Multiline)]
    private static partial Regex Key();
}
