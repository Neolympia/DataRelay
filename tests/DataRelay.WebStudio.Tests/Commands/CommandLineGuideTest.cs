using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using DataRelay.WebStudio.Common;
using Xunit;

namespace DataRelay.WebStudio.Tests.Commands;

// The exit codes are a contract with scripts and service managers, and the
// guide in docs/command-line.md is where that contract is read.
public sealed partial class CommandLineGuideTest
{
    // The guide's table lists every exit code with the number and name the
    // program really uses, and nothing else. A code added or renumbered
    // without the guide following would leave a script written against a
    // table that is quietly wrong.
    [Fact]
    public void Guide_ListsEveryExitCodeWithItsNumberAndName()
    {
        string guide = File.ReadAllText(Path.Combine(Repository.Root(), "docs", "command-line.md"));
        (int, string)[] rows = [.. Row().Matches(guide).Select(row => (int.Parse(row.Groups["number"].Value, CultureInfo.InvariantCulture), row.Groups["name"].Value))];

        (int, string)[] codes = [.. typeof(ExitCode).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral)
            .Select(field => ((int)field.GetRawConstantValue()!, field.Name))
            .OrderBy(code => code.Item1)];

        Assert.Equal(codes, rows);
    }

    [GeneratedRegex(@"^\| `(?<number>\d+)` \| `(?<name>\w+)` \| [^|]+ \|\r?$", RegexOptions.Multiline)]
    private static partial Regex Row();
}
