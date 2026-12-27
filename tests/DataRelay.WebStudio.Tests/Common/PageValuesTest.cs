using System.Reflection;
using System.Text.RegularExpressions;
using DataRelay.Contracts;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Search;
using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.AuditCopy;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Stations;
using Xunit;

namespace DataRelay.WebStudio.Tests.Common;

public sealed partial class PageValuesTest
{
    // Every value the server names and the page shows in words or acts on
    // (roles, grants, capabilities, audit actions, kinds of audit problem, the ways
    // an actor proved who they were but for "none", fields of the audit
    // copy's change, states of the audit copy and its problems, families of
    // values, states of a station, outcomes of a run, states of a PLC,
    // comparisons, events, states of a search, kinds of its sources, states
    // of a device it found, answers of a database and levels of protection
    // of a link's choice) is in the page's list of that family, and the
    // page's list holds no other: the same names, in any order. The page
    // keeps one table of texts per list, and shows its tabs by capability.
    // Risk: a value the server adds is shown by the page as nothing or as a
    // crash, a value it removes leaves a text nobody can reach, or a
    // capability renamed on one side hides a tab without a word.
    [Fact]
    public void EveryValueTheServerNamesIsInThePagesListOfItsFamily_AndTheListHoldsNoOther()
    {
        (string Family, string File, string[] Names, string[] Server)[] families =
        [
            ("Role", "roles.ts", ["roles"], Names<Role>()),
            ("Grant", "roles.ts", ["grants"], Names<Grant>()),
            ("Capability", "access.ts", ["Capability"], Names<Capability>()),
            ("AuditAction", "audit.ts", ["auditActions"], Names<AuditAction>()),
            ("AuditProblemKind", "audit.ts", ["AuditProblemKind"], Names<AuditProblemKind>()),
            ("AuditActor.Via", "audit.ts", ["plainVias"], [.. Constants(typeof(AuditActor)).Where(via => via != AuditActor.Nobody)]),
            ("AuditCopyChanged fields", "audit.ts", ["auditCopyFields"], FieldsOf("AuditCopy", "AuditCopyChanges.cs")),
            ("CredentialSet fields", "audit.ts", ["credentialFields"], FieldsOf("Credentials", "CredentialChanges.cs")),
            ("AuditCopyState", Path.Combine("auditCopy", "auditCopy.ts"), ["AuditCopyState"], Names<AuditCopyState>()),
            ("AuditCopyProblem", Path.Combine("auditCopy", "auditCopy.ts"), ["AuditCopyProblem"], Names<AuditCopyProblem>()),
            ("ValueFamily", "useFinding.ts", ["familyTexts"], Names<ValueFamily>()),
            ("StationStatus", "engine.ts", ["StationStatus"], Names<StationStatus>()),
            ("RunOutcome", "engine.ts", ["RunOutcome"], Names<RunOutcome>()),
            ("PlcState", Path.Combine("program", "browse.ts"), ["PlcState"], Names<PlcState>()),
            ("ComparisonOperator", Path.Combine("program", "model.ts"), ["Comparison"], Names<ComparisonOperator>()),
            ("EventKind", Path.Combine("program", "model.ts"), ["EventKind"], Names<EventKind>()),
            ("SearchState", Path.Combine("search", "search.ts"), ["SearchState"], Names<SearchState>()),
            ("SearchSourceKind", Path.Combine("search", "search.ts"), ["SearchSourceKind"], Names<SearchSourceKind>()),
            ("DeviceState", Path.Combine("search", "search.ts"), ["DeviceState"], Names<DeviceState>()),
            ("ConnectionStanding", Path.Combine("databases", "databases.ts"), ["ConnectionStanding"], Names<ConnectionStanding>()),
            ("ProtectionLevel", "catalog.ts", ["ProtectionLevel"], Names<ProtectionLevel>()),
        ];

        List<string> differences = [];
        foreach ((string family, string file, string[] names, string[] server) in families)
        {
            string[] page = [.. names.SelectMany(name => PageValues(file, name))];
            string[] expected = [.. server.Order(StringComparer.Ordinal)];
            if (!expected.SequenceEqual(page.Order(StringComparer.Ordinal)))
            {
                differences.Add($"{family}: the server has [{string.Join(", ", expected)}], web/src/{file} {string.Join(" and ", names)} have [{string.Join(", ", page)}]");
            }
        }

        Assert.Empty(differences);
    }

    private static string[] Names<T>() where T : struct, Enum => [.. Enum.GetNames<T>()];

    private static IEnumerable<string> Constants(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!);

    // The fields a service's changes name: each is the first argument of an
    // AuditChange in its source.
    private static string[] FieldsOf(string module, string file)
    {
        string source = File.ReadAllText(Path.Combine(Repository.Root(), "src", "DataRelay.WebStudio", module, file));
        return [.. AuditChangeField().Matches(source).Select(match => match.Groups["field"].Value)];
    }

    // The names of a list written as `const name = [...] as const`, of a
    // union written as `type Name = "a" | "b"`, or the keys of a table written
    // as `const name = { A: ..., B: ... }`, in the page's source.
    private static string[] PageValues(string file, string name)
    {
        string source = File.ReadAllText(Path.Combine(Repository.Root(), "src", "DataRelay.WebStudio", "web", "src", file));
        Match match = Regex.Match(source, $@"\bconst\s+{name}\s*=\s*\[(?<items>[^\]]*)\]\s*as const");
        if (!match.Success)
        {
            match = Regex.Match(source, $@"\btype\s+{name}\s*=\s*(?<items>(?:\s*\|?\s*""\w+"")+)\s*;");
        }

        if (!match.Success)
        {
            match = Regex.Match(source, $@"\bconst\s+{name}\s*=\s*\{{(?<items>[^}}]*)\}}");
            Assert.True(match.Success, $"web/src/{file} has no list, union or table named {name}");
            return [.. TableKey().Matches(match.Groups["items"].Value).Select(each => each.Groups["name"].Value)];
        }

        return [.. Quoted().Matches(match.Groups["items"].Value).Select(each => each.Groups["name"].Value)];
    }

    [GeneratedRegex("\"(?<name>\\w+)\"")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"^\s*(?<name>\w+)\s*:", RegexOptions.Multiline)]
    private static partial Regex TableKey();

    [GeneratedRegex("new AuditChange\\(\"(?<field>\\w+)\"")]
    private static partial Regex AuditChangeField();
}
