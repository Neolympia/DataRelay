using System.Text.Json;
using DataRelay.Engine.Logs;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Tests.Secrets;
using Microsoft.Extensions.Logging;
using Xunit;

namespace DataRelay.Engine.Tests.Logs;

public sealed partial class LogAliasesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("datarelay-aliases-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    // The same value has the same alias in every spelling of its case, and
    // under another data key another alias; tried with a station's name, a
    // PLC's URL and an IP address. An alias that changed from line to line
    // could not be followed through a log; one that did not depend on the key
    // could be recomputed by anybody from a guessed name.
    [Theory]
    [InlineData("Line1", "LINE1")]
    [InlineData("test://10.0.0.5:4840", "TEST://10.0.0.5:4840")]
    [InlineData("192.168.1.20", "192.168.1.20")]
    public void AnAlias_IsTheSameForTheSameValue_AndAnotherUnderAnotherKey(string value, string otherSpelling)
    {
        LogAliases one = Begun("one");
        LogAliases other = Begun("other");

        Assert.Matches("^alias-[0-9a-f]{8}$", one.AliasOf(value));
        Assert.Equal(one.AliasOf(value), one.AliasOf(otherSpelling));
        Assert.NotEqual(one.AliasOf(value), other.AliasOf(value));
    }

    // No known value reaches a provider in the clear: neither in the message,
    // nor in the exception's text with its stack, nor among the values a
    // provider may write one by one, nor in a scope it reads; the message
    // carries the aliases instead. Tried with a station, a transaction, a PLC
    // URL in an exception, and an SQL server and login in a field's free text,
    // as SqlClient's errors quote them. The journal and the event log keep
    // whatever reaches them, on a disk anybody with the machine can read.
    [Fact]
    public void NoKnownValue_ReachesAProvider_InAnyPartOfAnEntry()
    {
        LogAliases aliases = Begun("plant");
        aliases.Know(["sql01.plant.local", "dr_writer", "test://plc-press4.plant:4840"]);
        using var captured = new CapturingProvider();
        using ILoggerFactory factory = HiddenBehind(aliases, captured);
        ILogger logger = factory.CreateLogger("DataRelay.Test");

        using (Serving(logger, "Press4"))
        {
            Log.Crashed(
                logger,
                new InvalidOperationException("test://plc-press4.plant:4840: BadNotConnected"),
                "Press4",
                "FillLine",
                "Login failed for user 'dr_writer'. (server: sql01.plant.local)");
        }

        Entry entry = Assert.Single(captured.Entries);
        string everything = string.Join('\n', [entry.Message, entry.Exception ?? string.Empty, .. entry.Values, .. entry.Scopes]);
        foreach (string value in new[] { "Press4", "FillLine", "dr_writer", "sql01.plant.local", "plc-press4" })
        {
            Assert.DoesNotContain(value, everything, StringComparison.OrdinalIgnoreCase);
        }

        Assert.Null(entry.Exception);
        Assert.Contains(aliases.AliasOf("Press4"), entry.Message, StringComparison.Ordinal);
        Assert.Contains(aliases.AliasOf("test://plc-press4.plant:4840"), entry.Message, StringComparison.Ordinal);
        Assert.Contains("BadNotConnected", entry.Message, StringComparison.Ordinal);
    }

    // A filter written for one provider still applies to it behind the
    // aliases, and what passes it is still hidden; tried with a provider kept
    // to warnings, given an information entry and a warning. The Windows host
    // keeps the event log to warnings this way, and a filter lost would fill
    // it with every entry.
    [Fact]
    public void AProvidersOwnFilter_StillApplies_BehindTheAliases()
    {
        LogAliases aliases = Begun("plant");
        using var captured = new CapturingProvider();
        using ILoggerFactory factory = LoggerFactory.Create(logging => logging
            .AddProvider(captured)
            .AddFilter<CapturingProvider>(level => level >= LogLevel.Warning)
            .Services.HideLogsBehind(aliases));
        ILogger logger = factory.CreateLogger("DataRelay.Test");

        Log.Up(logger, "Press4");
        Log.Down(logger, "Press4");

        Assert.Equal($"Station {aliases.AliasOf("Press4")} down", Assert.Single(captured.Entries).Message);
    }

    // A tag's address logged in its own field stays readable and does not
    // become known; tried with a tag beside a station. The
    // address is the PLC programmer's own name for a member, and whoever
    // repairs a run has to find it in the program.
    [Fact]
    public void ATagsAddress_StaysReadable()
    {
        LogAliases aliases = Begun("plant");
        using var captured = new CapturingProvider();
        using ILoggerFactory factory = HiddenBehind(aliases, captured);

        Log.TagMissing(factory.CreateLogger("DataRelay.Test"), "Press4", "Line3/Start");

        Assert.Equal($"Station {aliases.AliasOf("Press4")}: tag Line3/Start not found", Assert.Single(captured.Entries).Message);
        Assert.Equal("Line3/Start", aliases.Hide("Line3/Start"));
    }

    // A field named like one of DataRelay's sensitive fields, logged under a
    // category not DataRelay's own, is hidden as free text and teaches the
    // aliases nothing, while under DataRelay's own the same entry is hidden
    // by its field; tried with a library's "Station" holding "Route-17" and
    // a known "Press4". ASP.NET's routing writes its endpoints as Endpoint:
    // learnt, they would fill the dictionary with values that name nothing
    // of the plant, and hide them in every later line.
    [Fact]
    public void ALibrarysFieldNamedLikeOurs_IsFreeText_AndTeachesNothing()
    {
        LogAliases aliases = Begun("plant");
        aliases.Know("Press4");
        using var captured = new CapturingProvider();
        using ILoggerFactory factory = HiddenBehind(aliases, captured);

        ILogger library = factory.CreateLogger("Library.Routing");
        ILogger own = factory.CreateLogger("DataRelay");

        Log.Up(library, "Route-17");
        Log.Up(library, "Press4");
        Log.Up(own, "Route-18");

        Assert.Equal(
            ["Station Route-17 up", $"Station {aliases.AliasOf("Press4")} up", $"Station {aliases.AliasOf("Route-18")} up"],
            captured.Entries.Select(entry => entry.Message));
        Assert.Equal("Route-17 down", aliases.Hide("Route-17 down"));
        Assert.Equal($"{aliases.AliasOf("Route-18")} down", aliases.Hide("Route-18 down"));
    }

    // In free text a known value is replaced only as a whole word, the longer
    // of two that overlap first, and as written whatever it holds; tried with
    // a station "Line" beside "Pipeline", a "Line10" beside "Line", and a name
    // holding the characters of a regular expression. Replacing inside words
    // would garble every message; a name read as a pattern would hide what it
    // matches, or fail to hide itself.
    [Fact]
    public void InFreeText_AKnownValue_IsReplacedAsAWholeWordOnly()
    {
        LogAliases aliases = Begun("plant");
        aliases.Know(["Line", "Line10", "A+B (1)"]);

        string hidden = aliases.Hide("Pipeline stopped; Line down; Line10 up; A+B (1) idle; AAB 1 idle");

        Assert.Equal(
            $"Pipeline stopped; {aliases.AliasOf("Line")} down; {aliases.AliasOf("Line10")} up; {aliases.AliasOf("A+B (1)")} idle; AAB 1 idle",
            hidden);
    }

    // A value told back shows what would act unseen in it as its code, a
    // line's end included. Tried with a certificate's name that goes on with
    // an entry of its own. Risk: a device writing lines into the log an
    // auditor reads.
    [Fact]
    public void AValueToldBack_CannotMakeUpALine()
    {
        LogAliases aliases = Begun("plant");
        string alias = aliases.HideField("CN=Press\nStation Line1 online\u001b[1A");

        Assert.Equal($@"PLC {alias} (CN=Press\nStation Line1 online\u001B[1A)", aliases.Tell($"PLC {alias}").Text);
    }

    // A computer's account is hidden with the domain a server writes before
    // it, as one value that is told back whole; any other known value leaves
    // what stands before a backslash as it is. Tried with SQL Server's refusal
    // of a service's login, and with a path. Risk: the plant's domain left in
    // the clear, or paths and instances hidden with the names they hold.
    [Fact]
    public void AComputersAccount_IsHiddenWithItsDomain()
    {
        LogAliases aliases = Begun("plant");
        aliases.Know(["HOST$", "Line1"]);

        string hidden = aliases.Hide(@"Login failed for user 'PLANT-DOM\HOST$'. See C:\Logs\Line1, HOST$");

        string whole = aliases.AliasOf(@"PLANT-DOM\HOST$");
        Assert.Equal($@"Login failed for user '{whole}'. See C:\Logs\{aliases.AliasOf("Line1")}, {aliases.AliasOf("HOST$")}", hidden);
        Assert.Contains(@"(PLANT-DOM\HOST$)", aliases.Tell(whole).Text, StringComparison.Ordinal);
    }

    // A value shorter than LogAliases.ShortestInText is left in free text but
    // hidden in a field of its own, and a template's own words are never
    // replaced, even by a station named like one of them; tried with a
    // station "L1" and a transaction named "faulted". Hiding short values in
    // free text would replace every "L1" or "10" in a message; replacing a
    // template's words would make the sentence unreadable.
    [Fact]
    public void AShortValue_IsHiddenInItsFieldOnly_AndTheTemplateStaysAsWritten()
    {
        LogAliases aliases = Begun("plant");
        using var captured = new CapturingProvider();
        using ILoggerFactory factory = HiddenBehind(aliases, captured);
        ILogger logger = factory.CreateLogger("DataRelay.Test");

        Log.Faulted(logger, "L1", "faulted", "L1 timed out");

        Assert.Equal(
            $"Station {aliases.AliasOf("L1")}: transaction {aliases.AliasOf("faulted")} faulted: L1 timed out",
            Assert.Single(captured.Entries).Message);
    }

    // An IP address met in any text is hidden whole and becomes known, so it
    // can be told back; a time, or a version with a letter before it, that
    // has the shape of one stays; tried with an IPv4 address with a port, an
    // IPv6 one, an IPv4 address mapped into IPv6, one after a colon,
    // 12:30:45 and V1.2.3.4.
    // Clients' addresses come in from outside and can never be known
    // beforehand, and Kestrel reports those on a dual-stack socket mapped.
    [Fact]
    public void AnAddressMet_IsHidden_AndToldBack()
    {
        LogAliases aliases = Begun("plant");

        string hidden = aliases.Hide("from 192.168.1.20:51515 and fe80::1 and ::ffff:10.1.2.3 and Remote:10.9.8.7 at 12:30:45 running V1.2.3.4");

        Assert.Equal(
            $"from {aliases.AliasOf("192.168.1.20")}:51515 and {aliases.AliasOf("fe80::1")} and {aliases.AliasOf("::ffff:10.1.2.3")} and Remote:{aliases.AliasOf("10.9.8.7")} at 12:30:45 running V1.2.3.4",
            hidden);
        Assert.Contains("(192.168.1.20)", aliases.Tell(hidden).Text, StringComparison.Ordinal);
    }

    // A certificate's distinguished name met in free text is hidden whole,
    // with every name in it, becomes known and can be told back, as the
    // protocol's library writes it in brackets or bare, a bare value running
    // to the next comma, semicolon, bracket or line end; a run of attributes
    // without a common name, or a common name inside a word, stays. The
    // library logs a PLC's certificate before DataRelay ever sees it, and
    // the certificate names the PLC and its host.
    [Fact]
    public void ADistinguishedNameMet_IsHiddenWhole_AndToldBack()
    {
        LogAliases aliases = Begun("plant");

        string hidden = aliases.Hide("Certificate rejected [CN=PLC-1/OPCUA-1-3, DC=plc1.plant.local] [A1B2], then CN=Press4 again; C=5, O=2 and XCN=no stay");

        Assert.Equal(
            $"Certificate rejected [{aliases.AliasOf("CN=PLC-1/OPCUA-1-3, DC=plc1.plant.local")}] [A1B2], then {aliases.AliasOf("CN=Press4 again")}; C=5, O=2 and XCN=no stay",
            hidden);
        Assert.Contains("(CN=PLC-1/OPCUA-1-3, DC=plc1.plant.local)", aliases.Tell(hidden).Text, StringComparison.Ordinal);
    }

    // A distinguished name followed by a comma and more words is hidden as any
    // other, and one of any length and any number of attributes takes a time
    // that follows its length. Tried with a name before ", then", and with
    // 10,000 attributes of which none is a common name, ending in a comma: a
    // time that grows with the square is past the limit there every time, while
    // one that follows the length takes milliseconds and passes it only when a
    // busy computer gives the test no turn for a second, so any of five tries
    // will do.
    // Risk: a name left readable for the word after it, and a certificate
    // made up by whatever answers at a PLC's address holding every log line,
    // since a text whose hiding takes too long is withheld whole.
    [Fact]
    public void ADistinguishedName_IsHiddenBeforeAComma_AndInATimeThatFollowsItsLength()
    {
        LogAliases aliases = Begun("plant");
        string made = string.Concat(Enumerable.Repeat("O=a,", 10_000));

        Assert.Equal($"refused {aliases.AliasOf("CN=Press4")}, then closed", aliases.Hide("refused CN=Press4, then closed"));
        Assert.Contains(made, Enumerable.Range(0, 5).Select(_ => aliases.Hide(made)));
    }

    // Certificates' names are remembered up to LogAliases.MostCertificateNames
    // and none longer than LogAliases.LongestValue: past either, a
    // name is still hidden but no longer told back, while a name of the plant
    // is still remembered; and an address counts towards its own limit in any
    // spelling. Risk: whatever answers at a PLC's address, with a new
    // certificate at each try, growing the dictionary, every write of it and
    // the time each log line takes, without end.
    [Fact]
    public void CertificatesNames_AreRememberedUpToALimit()
    {
        LogAliases aliases = Begun("plant");
        string tooLong = "CN=" + new string('x', LogAliases.LongestValue);
        string longHidden = aliases.Hide(tooLong);
        aliases.Know([.. Enumerable.Range(0, LogAliases.MostCertificateNames).Select(at => $"CN=made up {at}")]);
        aliases.Know([.. Enumerable.Range(0, LogAliases.MostAddresses).Select(at => $"010.{at / 65536}.{at / 256 % 256}.{at % 256}")]);

        string past = aliases.Hide("refused [CN=one more] from 010.200.0.1");
        aliases.Know("Press4");

        string last = aliases.AliasOf($"CN=made up {LogAliases.MostCertificateNames - 1}");
        Assert.Equal($"refused [{aliases.AliasOf("CN=one more")}] from {aliases.AliasOf("010.200.0.1")}", past);
        Assert.Equal(past, aliases.Tell(past).Text);
        Assert.Equal(aliases.AliasOf(tooLong), longHidden);
        Assert.Equal(longHidden, aliases.Tell(longHidden).Text);
        Assert.Contains("(CN=made up ", aliases.Tell(last).Text, StringComparison.Ordinal);
        Assert.Contains("(Press4)", aliases.Tell(aliases.AliasOf("Press4")).Text, StringComparison.Ordinal);
    }

    // What names the machine DataRelay runs on in every installation -
    // localhost, a loopback address, every interface - is never hidden, in
    // free text or in a sensitive field, and never becomes known, even when a
    // station reaches its PLC or its database there, nor when a dictionary
    // already holds them; a PLC's full URL on it still is. Tried with
    // localhost and LOCALHOST known from a station, localhost and 127.0.0.1
    // in the dictionary read at the start, 127.0.0.1, ::1, ::ffff:127.0.0.1,
    // 0.0.0.0, :: and [::1] in text, and 127.0.0.1, 127.0.0.1:4840 and
    // [::1]:4840 in the Address field; a value an address parser reads as
    // this machine without being written as an address ("0", "2130706433",
    // "0:12") is still hidden, since it may be a name. Hidden, the process's
    // own lines (a port taken on 0.0.0.0, the studio at localhost) would need
    // a running studio to be read, when the studio may be what failed to
    // start.
    [Fact]
    public void WhatNamesThisMachine_IsNeverHidden()
    {
        DataSeal seal = SealIn("plant", new PlainKeyKeeper());
        SealedFolder dictionary = LogAliases.SealedIn(_root, seal);
        seal.KeyFor("make it");
        string[] stored = ["localhost", "127.0.0.1"];
        string[] withPorts = ["127.0.0.1", "127.0.0.1:4840", "[::1]:4840"];
        string[] shortForms = ["0", "2130706433", "0:12"];
        dictionary.Write(LogAliases.DictionaryName, JsonSerializer.SerializeToUtf8Bytes(stored));
        var aliases = new LogAliases();
        Assert.True(aliases.Begin(seal, dictionary));
        aliases.Know(["localhost", "test://localhost:4840"]);
        string line = "studio at http://LOCALHOST:5100, 127.0.0.1 and ::1 and ::ffff:127.0.0.1, port taken on 0.0.0.0:5443 and :: and [::1]:5443";

        Assert.Equal(line, aliases.Hide(line));
        Assert.All(withPorts, address => Assert.Equal(address, aliases.HideField(address)));
        Assert.All(shortForms, name => Assert.Equal(aliases.AliasOf(name), aliases.HideField(name)));
        Assert.Equal($"PLC {aliases.AliasOf("test://localhost:4840")}", aliases.Hide("PLC test://localhost:4840"));
        Assert.Equal(line, aliases.Tell(line).Text);
    }

    // What became known is told back after a restart, from the dictionary
    // alone, naming each alias told back, and the dictionary holds no value
    // in the clear; tried with two stations known at once in one run and not
    // in the next. A station renamed or removed would otherwise leave every
    // older line of the log untellable, and an alias told back unnamed would
    // never reach the audit log.
    [Fact]
    public void AnAlias_IsToldBack_AfterARestart_FromTheDictionaryAlone()
    {
        DataSeal seal = SealIn("plant", new PlainKeyKeeper());
        var first = new LogAliases();
        Assert.True(first.Begin(seal, LogAliases.SealedIn(_root, seal)));
        first.Know(["Press4", "Press5"]);
        string four = first.AliasOf("Press4");
        string five = first.AliasOf("Press5");

        var next = new LogAliases();
        Assert.True(next.Begin(seal, LogAliases.SealedIn(_root, seal)));

        LogTranslation told = next.Tell($"down: {four}, {five}");
        Assert.Equal($"down: {four} (Press4), {five} (Press5)", told.Text);
        Assert.Equal(new[] { four, five }.Order(StringComparer.Ordinal), told.ToldBack);
        string kept = File.ReadAllText(Path.Combine(_root, LogAliases.DictionaryName + DataSeal.Extension));
        Assert.DoesNotContain("Press4", kept, StringComparison.Ordinal);
        Assert.DoesNotContain("Press5", kept, StringComparison.Ordinal);
    }

    // Client addresses are remembered up to LogAliases.MostAddresses: past
    // them a new one is still hidden but no longer told back, while a name
    // of the plant is still remembered, and what was remembered is kept
    // across a restart. Tried with the limit reached in one go, then one
    // more address and one more station. Risk: a network sending from ever
    // new addresses growing the dictionary, and every write of it, without
    // end; or a limit that costs the plant's names their translation.
    [Fact]
    public void ClientAddresses_AreRememberedUpToALimit_NamesAlways()
    {
        DataSeal seal = SealIn("plant", new PlainKeyKeeper());
        var aliases = new LogAliases();
        Assert.True(aliases.Begin(seal, LogAliases.SealedIn(_root, seal)));
        aliases.Know([.. Enumerable.Range(0, LogAliases.MostAddresses).Select(at => $"10.{at / 65536}.{at / 256 % 256}.{at % 256}")]);

        string past = aliases.HideField("10.200.0.1");
        aliases.Know("Press4");

        var next = new LogAliases();
        Assert.True(next.Begin(seal, LogAliases.SealedIn(_root, seal)));
        string first = aliases.AliasOf("10.0.0.1");
        string press = aliases.AliasOf("Press4");
        Assert.Equal(aliases.AliasOf("10.200.0.1"), past);
        Assert.Equal($"{first} (10.0.0.1), {past}, {press} (Press4)", next.Tell($"{first}, {past}, {press}").Text);
    }

    // An address DataRelay itself connects to is remembered even when log
    // lines have brought as many as are remembered of theirs. Tried with that
    // many met in free text, a few hundred a line since a line that takes a
    // second to hide is withheld whole, then one more met and one of a PLC. Risk:
    // whoever can put addresses in a log line, or in a request that reaches
    // one, leaving the next PLC's alias untellable for good.
    [Fact]
    public void AnAddressOfThePlants_IsRemembered_WhateverTheLogsBrought()
    {
        LogAliases aliases = Begun("plant");
        foreach (int[] line in Enumerable.Range(0, LogAliases.MostAddresses).Chunk(256))
        {
            aliases.Hide(string.Join(' ', line.Select(at => $"10.{at / 65536}.{at / 256 % 256}.{at % 256}")));
        }

        string met = aliases.Hide("10.200.0.1");
        aliases.Know("10.200.0.2");

        string plc = aliases.AliasOf("10.200.0.2");
        Assert.Equal($"{met}, {plc} (10.200.0.2)", aliases.Tell($"{met}, {plc}").Text);
    }

    // No value longer than LogAliases.LongestValue is remembered, whoever
    // names it: it is hidden in its field and not told back. Risk: one
    // station or credential with a name of a megabyte slowing every log line
    // and every write of the dictionary, for good.
    [Fact]
    public void AValueTooLongToBeAName_IsHiddenInItsField_AndNotRemembered()
    {
        LogAliases aliases = Begun("plant");
        string longest = new('x', LogAliases.LongestValue);
        aliases.Know([longest, longest + "y"]);

        string hidden = aliases.HideField(longest + "y");

        Assert.Equal(aliases.AliasOf(longest + "y"), hidden);
        Assert.Equal(hidden, aliases.Tell(hidden).Text);
        Assert.Contains(longest, aliases.Tell(aliases.AliasOf(longest)).Text, StringComparison.Ordinal);
    }

    // A long value is told in full once in a text, at its alias's first
    // place, and a short one at every place, so a translation stays within a
    // few times the text's length. Tried with the alias of a value of 1,000
    // characters written 1,000 times. Risk: a text of a megabyte that repeats
    // one alias taking gigabytes, and with them the stations.
    [Fact]
    public void ALongValue_IsToldInFullOnce()
    {
        LogAliases aliases = Begun("plant");
        string value = new('x', 1_000);
        aliases.Know([value, "Press4"]);
        string alias = aliases.AliasOf(value);
        string press = aliases.AliasOf("Press4");

        LogTranslation told = aliases.Tell(string.Join(' ', Enumerable.Repeat(alias, 1_000)) + $" {press} {press}");

        Assert.Equal($"{alias} ({value}) " + string.Join(' ', Enumerable.Repeat(alias, 999)) + $" {press} (Press4) {press} (Press4)", told.Text);
    }

    // A value made known after a translation is told back by the next one;
    // tried with a station known between two lines. The aliases told back
    // are built once for speed, and a stale table would leave every name
    // learnt since untellable.
    [Fact]
    public void AValueKnownAfterATranslation_IsToldBackByTheNext()
    {
        LogAliases aliases = Begun("plant");
        string alias = aliases.AliasOf("Press4");
        Assert.Equal(alias, aliases.Tell(alias).Text);

        aliases.Know("Press4");

        Assert.Equal($"{alias} (Press4)", aliases.Tell(alias).Text);
    }

    // Beginning writes the dictionary only for what was learnt before it:
    // one that begins with nothing new leaves the file as it was. The
    // terminal reads the dictionary beside a running service, and writing it
    // back would lose whatever the service added meanwhile.
    [Fact]
    public void Beginning_WithNothingLearnt_LeavesTheDictionaryAlone()
    {
        DataSeal seal = SealIn("plant", new PlainKeyKeeper());
        var writer = new LogAliases();
        writer.Begin(seal, LogAliases.SealedIn(_root, seal));
        writer.Know("Press4");
        string file = Path.Combine(_root, LogAliases.DictionaryName + DataSeal.Extension);
        byte[] before = File.ReadAllBytes(file);

        Assert.True(new LogAliases().Begin(seal, LogAliases.SealedIn(_root, seal)));

        Assert.Equal(before, File.ReadAllBytes(file));
    }

    // What was learnt before the aliases began is written into the
    // dictionary when they begin, beside what it held, and a dictionary that
    // opens does not count as one that will not; tried with a station known
    // before beginning over a dictionary that holds another. A value learnt
    // early (the first lines of a start) would otherwise never be told back
    // after a restart, and a sound dictionary taken for one that will not
    // open would be set aside with every value it holds.
    [Fact]
    public void ValuesLearntBeforeBeginning_AreWritten_AndASoundDictionaryOpens()
    {
        DataSeal seal = SealIn("plant", new PlainKeyKeeper());
        var first = new LogAliases();
        Assert.True(first.Begin(seal, LogAliases.SealedIn(_root, seal)));
        first.Know("Press4");

        var early = new LogAliases();
        early.Know("Press5");
        Assert.True(early.Begin(seal, LogAliases.SealedIn(_root, seal)));
        Assert.False(early.DictionaryWillNotOpen);

        var next = new LogAliases();
        Assert.True(next.Begin(seal, LogAliases.SealedIn(_root, seal)));
        string four = next.AliasOf("Press4");
        string five = next.AliasOf("Press5");
        Assert.Equal($"{four} (Press4), {five} (Press5)", next.Tell($"{four}, {five}").Text);
    }

    // A dictionary that will not open is never written over by what is
    // learnt, and is set aside unchanged on StartAnew, a new one beginning
    // with what is known; tried with a file of garbage and a value learnt
    // after it. Writing over it would lose every value it held; leaving it
    // in place would keep every value learnt from then on nowhere.
    [Fact]
    public void ADictionaryThatWillNotOpen_IsNeverWrittenOver_AndIsSetAsideWhole()
    {
        (DataSeal seal, string file, LogAliases aliases) = BegunOverGarbage();
        aliases.Know("Press4");

        Assert.True(aliases.DictionaryWillNotOpen);
        Assert.Equal(Garbage, File.ReadAllBytes(file));

        string? aside = aliases.StartAnew(new ManualClock());

        Assert.Equal(file + ".unreadable-20260924T080000Z", aside);
        Assert.Equal(Garbage, File.ReadAllBytes(aside!));
        Assert.False(aliases.DictionaryWillNotOpen);
        var next = new LogAliases();
        Assert.True(next.Begin(seal, LogAliases.SealedIn(_root, seal)));
        Assert.Equal($"{aliases.AliasOf("Press4")} (Press4)", next.Tell(aliases.AliasOf("Press4")).Text);
    }

    // A dictionary that cannot be read at all when StartAnew runs is left
    // where it is, unchanged, and still counts as not open; tried with the
    // file held so that it can be renamed but not read. A backup or an
    // antivirus can hold a sound dictionary for a moment, and setting it
    // aside would lose every value it holds.
    [Fact]
    public void ADictionaryThatCannotBeRead_StaysWhereItIs()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows lets a file be renamed but not read while another handle holds it.");
        (_, string file, LogAliases aliases) = BegunOverGarbage();

        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Delete))
        {
            Assert.Null(aliases.StartAnew(TimeProvider.System));
        }

        Assert.True(aliases.DictionaryWillNotOpen);
        Assert.Equal(Garbage, File.ReadAllBytes(file));
        Assert.Single(Directory.EnumerateFiles(_root, LogAliases.DictionaryName + "*"));
    }

    // Before the aliases begin, and with a data key that will not open, a log
    // reaches its provider as it was written: nothing could ever tell an
    // alias back, and whoever repairs the machine has to read what happened.
    // Tried with a key kept by another machine.
    [Fact]
    public void WithoutAKeyThatOpens_LogsStayInTheClear()
    {
        DataSeal made = SealIn("plant", new PlainKeyKeeper());
        made.KeyFor("make it");
        DataSeal elsewhere = SealIn("plant", new RefusingKeyKeeper());
        var aliases = new LogAliases();
        aliases.Know("Press4");
        using var captured = new CapturingProvider();
        using ILoggerFactory factory = HiddenBehind(aliases, captured);

        Assert.False(aliases.Begin(elsewhere, LogAliases.SealedIn(_root, elsewhere)));
        Log.Down(factory.CreateLogger("DataRelay.Test"), "Press4");

        Assert.Equal("Station Press4 down", Assert.Single(captured.Entries).Message);
    }

    // A known value is hidden in free text whatever the case it is written
    // in, as the aliases themselves are one for every case; tried with a
    // station known as "Press4" and written in three cases. Risk: a name
    // written in capitals by a library staying in the clear in a log that is
    // meant to carry no name of the plant.
    [Fact]
    public void InFreeText_AKnownValue_IsHiddenWhateverItsCase()
    {
        LogAliases aliases = Begun("plant");
        aliases.Know("Press4");

        string hidden = aliases.Hide("press4 and PRESS4 and Press4 stopped");

        Assert.Equal($"{aliases.AliasOf("Press4")} and {aliases.AliasOf("Press4")} and {aliases.AliasOf("Press4")} stopped", hidden);
    }

    // In free text the longest known value that matches wins, so a PLC's URL
    // is hidden whole and not cut by its host, which is known too and shorter,
    // and a station is not cut by another whose name begins its own;
    // and a value of exactly LogAliases.ShortestInText characters is hidden
    // there, one character fewer is not. Risk: the host replaced inside the
    // URL, so that a part of the URL's shape stays in the log, the end of a
    // station's name left in the clear, or a value of the shortest length
    // left in the clear.
    [Fact]
    public void InFreeText_TheLongestKnownValueWins_AndTheShortestLengthIsHidden()
    {
        LogAliases aliases = Begun("plant");
        aliases.Know(["plc-press4.plant", "test://plc-press4.plant:4840", "Ab3", "L1", "Line4", "Line4-East"]);

        string hidden = aliases.Hide("connecting test://plc-press4.plant:4840 failed on Ab3 and L1 for Line4-East");

        Assert.Equal($"connecting {aliases.AliasOf("test://plc-press4.plant:4840")} failed on {aliases.AliasOf("Ab3")} and L1 for {aliases.AliasOf("Line4-East")}", hidden);
    }

    // A value logged in a sensitive field becomes known when it is hidden:
    // free text hidden afterwards hides it too, and the field of a value
    // that is only white space, or of aliases not begun, is handed back as it
    // is. Risk: a station name met first in a field and then in an exception's
    // text, which would reach the log in the clear.
    [Fact]
    public void AValueHiddenInAField_BecomesKnown_AndTheEmptyOrInactiveStayAsTheyAre()
    {
        LogAliases aliases = Begun("plant");

        string field = aliases.HideField("Route-9");

        Assert.Equal(aliases.AliasOf("Route-9"), field);
        Assert.Equal($"{field} timed out", aliases.Hide("Route-9 timed out"));
        Assert.Equal("  ", aliases.HideField("  "));
        Assert.Equal(string.Empty, aliases.HideField(string.Empty));
        Assert.Equal("Route-9", new LogAliases().HideField("Route-9"));
    }

    // Before the aliases begin, free text is handed back as it is, even when
    // it holds an address that would be hidden afterwards: with no key there
    // is no alias to give. Risk: a log line thrown out for lack of a key,
    // when whoever repairs the machine has to read what happened.
    [Fact]
    public void BeforeTheAliasesBegin_FreeTextIsLeftAlone()
    {
        Assert.Equal("from 10.0.0.5 failed", new LogAliases().Hide("from 10.0.0.5 failed"));
    }

    // What cannot be a name is never known: nothing, white space, and an
    // alias itself, which would otherwise be aliased again and could no
    // longer be told back. Risk: an alias in a log hidden under another one.
    [Fact]
    public void WhatCannotBeAName_IsNeverKnown()
    {
        LogAliases aliases = Begun("plant");
        string alias = aliases.AliasOf("Press4");

        aliases.Know([null, " ", alias]);

        Assert.Equal($"{alias} stays", aliases.Hide($"{alias} stays"));
    }

    // A value logged in a sensitive field is known before any other field of
    // the same entry is hidden, so a name that comes first in the entry's
    // free text is hidden as well as the one in the field; tried with a
    // detail written before the station it names, read in the message and
    // among the values a provider may write one by one. Risk: the first
    // mention of a name staying in the clear because its field came after it.
    [Fact]
    public void ASensitiveField_IsKnownBeforeTheEntrysOtherFieldsAreHidden()
    {
        LogAliases aliases = Begun("plant");
        using var captured = new CapturingProvider();
        using ILoggerFactory factory = HiddenBehind(aliases, captured);

        Log.DetailFirst(factory.CreateLogger("DataRelay.Test"), "Route-9 timed out", "Route-9");

        Entry entry = Assert.Single(captured.Entries);
        Assert.Equal($"{aliases.AliasOf("Route-9")} timed out on station {aliases.AliasOf("Route-9")}", entry.Message);
        Assert.Contains($"{aliases.AliasOf("Route-9")} timed out", entry.Values);
    }

    // A scope's state is hidden only when the aliases are active: before
    // they begin a provider is handed the state as the caller gave it, and
    // after, a hidden one. Risk: scopes wrapped, and their kind lost to the
    // providers that read it, while there is nothing to hide.
    [Fact]
    public void AScopesState_IsHandedOverAsGiven_UntilTheAliasesBegin()
    {
        var aliases = new LogAliases();
        using var scopes = new ScopeStates();
        using ILoggerFactory factory = HiddenBehind(aliases, scopes);
        ILogger logger = factory.CreateLogger("DataRelay.Test");
        using (Serving(logger, "Press4"))
        {
        }

        DataSeal seal = SealIn("plant", new PlainKeyKeeper());
        Assert.True(aliases.Begin(seal, LogAliases.SealedIn(Path.Combine(_root, "plant"), seal)));
        using (Serving(logger, "Press4"))
        {
        }

        Assert.Equal([false, true], scopes.Hidden);
    }

    // Each of the fields DataRelay's own messages name the plant in hides its
    // value, unknown before, and makes it known; tried with "Route-9" in each
    // field under DataRelay's own category. A field dropped from the list
    // would leave in the clear every value it carries that no station names
    // beforehand, such as a client's certificate subject or a syslog server.
    [Theory]
    [InlineData("Station")]
    [InlineData("Transaction")]
    [InlineData("File")]
    [InlineData("Endpoint")]
    [InlineData("Subject")]
    [InlineData("Procedure")]
    [InlineData("Address")]
    [InlineData("Destination")]
    public void EachSensitiveField_HidesItsValue_AndMakesItKnown(string field)
    {
        LogAliases aliases = Begun("plant");
        using var captured = new CapturingProvider();
        using ILoggerFactory factory = HiddenBehind(aliases, captured);
        Action<ILogger, string, Exception?> seen = LoggerMessage.Define<string>(LogLevel.Warning, new EventId(7), "Seen {" + field + "}");

        seen(factory.CreateLogger("DataRelay.Test"), "Route-9", null);

        Assert.Equal($"Seen {aliases.AliasOf("Route-9")}", Assert.Single(captured.Entries).Message);
        Assert.Equal($"{aliases.AliasOf("Route-9")} later", aliases.Hide("Route-9 later"));
    }

    // An entry or a scope whose state is not a list of values, as a library
    // may hand over a plain text, is hidden as free text, and the log call
    // does not fail; tried with a known station in a text entry and a text
    // scope. A log call that threw would stop whatever the library was doing;
    // one passed on unhidden would carry the name in the clear.
    [Fact]
    public void AStateThatIsNoListOfValues_IsHiddenAsFreeText()
    {
        LogAliases aliases = Begun("plant");
        aliases.Know("Press4");
        using var captured = new CapturingProvider();
        using ILoggerFactory factory = HiddenBehind(aliases, captured);
        ILogger logger = factory.CreateLogger("Library.Plain");

        using (logger.BeginScope("serving Press4"))
        {
            logger.Log(LogLevel.Warning, default, "Press4 stopped", null, (state, _) => state);
        }

        Entry entry = Assert.Single(captured.Entries);
        Assert.Equal($"{aliases.AliasOf("Press4")} stopped", entry.Message);
        Assert.Equal([$"serving {aliases.AliasOf("Press4")}"], entry.Scopes);
    }

    // Records, for each scope begun, whether the state it was handed is a
    // hidden one.
    private sealed class ScopeStates : ILoggerProvider
    {
        public List<bool> Hidden { get; } = [];

        public ILogger CreateLogger(string categoryName) => new Recording(this);

        public void Dispose()
        {
        }

        private sealed class Recording(ScopeStates provider) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull
            {
                provider.Hidden.Add(state is HiddenState);
                return null;
            }

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
            }
        }
    }

    private DataSeal SealIn(string name, IDataKeyKeeper keeper) => new(Path.Combine(_root, name), keeper, _root);

    private static readonly byte[] Garbage = [1, 2, 3, 4, 5];

    // Aliases begun over a dictionary file that will not unseal, under a key
    // made before it, since no key is made where sealed files already lie.
    private (DataSeal Seal, string File, LogAliases Aliases) BegunOverGarbage()
    {
        DataSeal seal = SealIn("plant", new PlainKeyKeeper());
        seal.KeyFor("make it");
        string file = Path.Combine(_root, LogAliases.DictionaryName + DataSeal.Extension);
        File.WriteAllBytes(file, Garbage);
        var aliases = new LogAliases();
        Assert.True(aliases.Begin(seal, LogAliases.SealedIn(_root, seal)));
        return (seal, file, aliases);
    }

    private LogAliases Begun(string name)
    {
        DataSeal seal = SealIn(name, new PlainKeyKeeper());
        var aliases = new LogAliases();
        Assert.True(aliases.Begin(seal, LogAliases.SealedIn(Path.Combine(_root, name), seal)));
        return aliases;
    }

    private static ILoggerFactory HiddenBehind(LogAliases aliases, ILoggerProvider provider) =>
        LoggerFactory.Create(logging => logging.AddProvider(provider).Services.HideLogsBehind(aliases));

    private static readonly Func<ILogger, string, IDisposable?> Serving = LoggerMessage.DefineScope<string>("Serving {Station}");

    private sealed record Entry(string Message, string? Exception, IReadOnlyList<string> Values, IReadOnlyList<string> Scopes);

    // Keeps what a provider is handed, as the console or the event log would
    // write it: the message, the exception, every value, every scope.
    private sealed class CapturingProvider : ILoggerProvider, ISupportExternalScope
    {
        private IExternalScopeProvider? _scopes;

        public List<Entry> Entries { get; } = [];

        public ILogger CreateLogger(string categoryName) => new Capturing(this);

        public void SetScopeProvider(IExternalScopeProvider scopeProvider) => _scopes = scopeProvider;

        public void Dispose()
        {
        }

        private sealed class Capturing(CapturingProvider provider) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                List<string> scopes = [];
                provider._scopes?.ForEachScope((scope, list) =>
                {
                    list.Add(scope?.ToString() ?? string.Empty);
                    if (scope is IEnumerable<KeyValuePair<string, object?>> pairs)
                    {
                        list.AddRange(pairs.Select(pair => pair.Value?.ToString() ?? string.Empty));
                    }
                }, scopes);
                List<string> values = state is IEnumerable<KeyValuePair<string, object?>> each ? [.. each.Select(pair => pair.Value?.ToString() ?? string.Empty)] : [];
                provider.Entries.Add(new Entry(formatter(state, exception), exception?.ToString(), values, scopes));
            }
        }
    }

    // As the engine logs: through messages the compiler writes.
    private static partial class Log
    {
        [LoggerMessage(EventId = 1, Level = LogLevel.Error, Message = "Station {Station}: transaction {Transaction} faulted: {Detail}")]
        public static partial void Crashed(ILogger logger, Exception exception, string station, string transaction, string detail);

        [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "Station {Station}: transaction {Transaction} faulted: {Detail}")]
        public static partial void Faulted(ILogger logger, string station, string transaction, string detail);

        [LoggerMessage(EventId = 3, Level = LogLevel.Warning, Message = "Station {Station} down")]
        public static partial void Down(ILogger logger, string station);

        [LoggerMessage(EventId = 4, Level = LogLevel.Information, Message = "Station {Station} up")]
        public static partial void Up(ILogger logger, string station);

        [LoggerMessage(EventId = 6, Level = LogLevel.Warning, Message = "{Detail} on station {Station}")]
        public static partial void DetailFirst(ILogger logger, string detail, string station);

        [LoggerMessage(EventId = 5, Level = LogLevel.Warning, Message = "Station {Station}: tag {Tag} not found")]
        public static partial void TagMissing(ILogger logger, string station, string tag);
    }
}
