using CsCheck;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Secrets;
using Xunit;

namespace DataRelay.Engine.Tests.Logs;

// An alias is followed through a log and told back long after: what makes
// that possible has to hold for any value a plant may name.
[Collection(PropertyTests.Name)]
public sealed class LogAliasesPropertyTest : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-aliases-property-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // Any value has one alias, alias- and eight lowercase hexadecimal
    // digits, for every spelling DataRelay takes for the same name (equal
    // without regard to case, as names are compared, with white space
    // around), and two values that are different names have two. Risk: one
    // station logged under two aliases, which nobody could follow through a
    // log, or two under one, which mixes their lines.
    [Fact]
    public void AnyValue_HasOneAliasForEverySpellingOfIt()
    {
        LogAliases aliases = Begun("one");

        Gen.Select(TextFuzz.Any, Gen.ULong, TextFuzz.Any).Sample((value, cases, other) =>
        {
            string alias = aliases.AliasOf(value);

            Assert.Matches("^alias-[0-9a-f]{8}$", alias);
            foreach (string spelling in new[] { Respelt(value, cases), value.ToUpperInvariant(), value.ToLowerInvariant(), $" \t{value}\n" })
            {
                if (string.Equals(spelling.Trim(), value.Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    Assert.Equal(alias, aliases.AliasOf(spelling));
                }
            }

            if (!string.Equals(other.Trim(), value.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                Assert.NotEqual(alias, aliases.AliasOf(other));
            }
        }, iter: 5000);
    }

    // Any values made known in one run are each told back by their alias
    // in the next, from the dictionary alone, with the alias named as told
    // back, what would act unseen in the value written as its code. Risk: a station renamed or removed, or a value the dictionary
    // does not keep as it was given, leaving the older lines of the log
    // untellable.
    [Fact]
    public void AnyValueKnown_IsToldBackAfterARestart()
    {
        // A value that names something of the plant: never an alias, nor
        // white space, nor this machine, which are never known.
        Gen<string> named = TextFuzz.Any.Select(text => "x" + text);

        named.Array[1, 6].Sample(values =>
        {
            string folder = Directory.CreateDirectory(Path.Combine(_root, Guid.NewGuid().ToString("N"))).FullName;
            var seal = new DataSeal(Path.Combine(folder, "secrets"), new PlainKeyKeeper(), folder);
            var first = new LogAliases();
            Assert.True(first.Begin(seal, LogAliases.SealedIn(folder, seal)));
            first.Know(values);

            var next = new LogAliases();
            Assert.True(next.Begin(seal, LogAliases.SealedIn(folder, seal)));
            foreach (string value in values)
            {
                string alias = first.AliasOf(value);
                LogTranslation told = next.Tell(alias);

                Assert.Equal([alias], told.ToldBack);
                Assert.Contains($"({VisibleText.Of(value.Trim())}", told.Text, StringComparison.OrdinalIgnoreCase);
            }
        }, iter: 300);
    }

    // Each letter in upper or lower case as the bits of cases say.
    private static string Respelt(string value, ulong cases) =>
        string.Concat(value.Select((letter, at) => (cases >> (at % 64) & 1) == 0 ? char.ToLowerInvariant(letter) : char.ToUpperInvariant(letter)));

    private LogAliases Begun(string name)
    {
        string folder = Path.Combine(_root, name);
        var seal = new DataSeal(Path.Combine(folder, "secrets"), new PlainKeyKeeper(), folder);
        var aliases = new LogAliases();
        Assert.True(aliases.Begin(seal, LogAliases.SealedIn(folder, seal)));
        return aliases;
    }
}
