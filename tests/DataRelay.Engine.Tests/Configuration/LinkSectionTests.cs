using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;
using Xunit;

namespace DataRelay.Engine.Tests.Configuration;

// A station's "plc" and "database" parts, each one section named by the piece
// that reads it, on the test pieces: what the engine decides before and after
// the piece reads its section is the same for every piece.
public sealed class LinkSectionTests
{
    private static readonly PieceCatalog Catalog = new(
        [new TestController()],
        [new TestProtocol("test"), new TestProtocol("silent")],
        [new TestBridge("test", TestCatalog.Name)],
        [new TestDatabaseProvider("test")]);

    // A part holding two sections, their names apart or only by case, is
    // refused at the part with its own code and the count among its values,
    // and neither section is read: both are wrong here, and neither says so.
    // Risk: a station reaching its PLC, or running its procedures, by
    // whichever section the file happened to list first.
    [Theory]
    [InlineData("test", "silent")]
    [InlineData("test", "TEST")]
    public void APartHoldingTwoSections_IsRefusedAtThePart(string first, string second)
    {
        List<ConfigurationError> plc = [];
        Assert.Null(PlcLinkParser.Parse(Part((first, "{}"), (second, "{}")), TestController.Instance, Catalog, plc));
        List<ConfigurationError> database = [];
        Assert.Null(DatabaseLinkParser.Parse(Database("Db", (first, "{}"), (second, "{}")), Catalog, database));

        Assert.Equal(("Plc", StationCodes.StationPlcMany, 2), Single(plc));
        Assert.Equal(("Database", StationCodes.StationDatabaseMany, 2), Single(database));
    }

    // A section no piece of the catalog reads is refused at the part, naming
    // the section as written. Risk: a station whose PLC or database nobody
    // can reach accepted, or refused with a message about a field the file
    // never had.
    [Fact]
    public void ASectionNoPieceReads_IsRefusedNamingIt()
    {
        List<ConfigurationError> errors = [];
        PlcLinkParser.Parse(Part(("modbus", "{}")), TestController.Instance, Catalog, errors);
        DatabaseLinkParser.Parse(Database("Db", ("mongo", "{}")), Catalog, errors);

        Assert.Equal(
            [("Plc", StationCodes.StationPlcUnknown, "modbus"), ("Database", StationCodes.StationDatabaseUnknown, "mongo")],
            errors.Select(error => (error.Path, error.Code, (string)error.Values!["text"])));
    }

    // A section is found whatever the case its name is written in, as every
    // property of the file is, and gives the piece that reads it with what it
    // read. Risk: a file written by hand refused for a capital that every
    // other key may have, or its connection handed to another piece.
    [Fact]
    public void ASection_IsFoundWhateverItsCase()
    {
        List<ConfigurationError> errors = [];

        Assert.Equal<(IPlcProtocol, PlcConnection)?>(
            (Catalog.Protocols[0], new TestConnection("a")),
            PlcLinkParser.Parse(Part(("TEST", """{"host":"a"}""")), TestController.Instance, Catalog, errors));
        Assert.Equal(
            new DatabaseLink(Catalog.Providers[0], new TestDatabaseConnection(), "Db"),
            DatabaseLinkParser.Parse(Database("Db", ("Test", "{}")), Catalog, errors));
        Assert.Empty(errors);
    }

    // A section that its piece's record cannot hold (a field it does not
    // know, a value of the wrong kind, null) is refused at the section with
    // its own code, as strictly as the rest of the file. Risk: a misspelt
    // field ignored in a file that drives machinery.
    [Theory]
    [InlineData("""{"host":"a","port":1}""")]
    [InlineData("""{"host":1}""")]
    [InlineData("null")]
    [InlineData("[]")]
    public void ASectionItsRecordCannotHold_IsRefusedAtTheSection(string section)
    {
        List<ConfigurationError> errors = [];

        Assert.Null(PlcLinkParser.Parse(Part(("test", section)), TestController.Instance, Catalog, errors));

        ConfigurationError refusal = Assert.Single(errors);
        Assert.Equal(("Plc.Test", FieldCodes.SectionUnreadable), (refusal.Path, refusal.Code));
    }

    // A protocol that does not speak to the station's controller is refused
    // at its section, naming both, the protocol by its label for the page to
    // translate, even when its section is right. Risk: a PLC sent addresses
    // written for another kind of controller.
    [Fact]
    public void AProtocolNotSpeakingToTheController_IsRefusedAtItsSection()
    {
        List<ConfigurationError> errors = [];

        Assert.Null(PlcLinkParser.Parse(Part(("silent", """{"host":"a"}""")), TestController.Instance, Catalog, errors));

        ConfigurationError refusal = Assert.Single(errors);
        Assert.Equal(("Plc.Silent", StationCodes.StationPlcUnsupported), (refusal.Path, refusal.Code));
        Assert.Equal(("Test", Catalog.Protocols[1].Label), ((string)refusal.Values!["controller"], (string)refusal.Values["protocol"]));
    }

    // The credential is the engine's to read, beside the section and
    // whatever the provider: required, and held to the rule on names, at the
    // one field that names it, a name refused among its values for the
    // page's sentence. Risk: a provider left to check the name and
    // forgetting it, a name that leaves the credentials' folder, and a
    // sentence without the name it refuses.
    [Theory]
    [InlineData(null, FieldCodes.ValueRequired, null)]
    [InlineData(" ", FieldCodes.ValueRequired, null)]
    [InlineData("../keys", StationCodes.StationConnectionNameInvalid, "../keys")]
    public void TheCredential_IsReadBesideTheSection_AndHeldToTheRuleOnNames(string? credential, string code, string? name)
    {
        List<ConfigurationError> errors = [];

        Assert.Null(DatabaseLinkParser.Parse(Database(credential, ("test", "{}")), Catalog, errors));

        ConfigurationError refusal = Assert.Single(errors);
        Assert.Equal((DatabaseLink.CredentialPath, code), (refusal.Path, refusal.Code));
        Assert.Equal(name, refusal.Values?.GetValueOrDefault("name"));
    }

    // A part missing, or holding no section, is refused at the part with its
    // own code, and its values list the sections the catalog's pieces read,
    // each quoted, for the page's sentence. Risk: a person told a part is
    // missing and not what would do.
    [Fact]
    public void APartMissingOrEmpty_IsRefusedListingTheSectionsThatWould()
    {
        List<ConfigurationError> errors = [];

        PlcLinkParser.Parse(null, TestController.Instance, Catalog, errors);
        PlcLinkParser.Parse(Part(), TestController.Instance, Catalog, errors);
        DatabaseLinkParser.Parse(Database("Db"), Catalog, errors);

        Assert.Equal(
            [
                ("Plc", StationCodes.StationPlcMissing, "\"test\", \"silent\""),
                ("Plc", StationCodes.StationPlcMissing, "\"test\", \"silent\""),
                ("Database", StationCodes.StationDatabaseMissing, "\"test\"")
            ],
            errors.Select(error => (error.Path, error.Code, (string)error.Values!["sections"])));
    }

    // A section its provider refuses and a credential that breaks the rule
    // are both told at once, each at its own path, since neither depends on
    // the other. Risk: a person fixing one mistake only to be told of the
    // next.
    [Fact]
    public void ASectionAndACredentialBothWrong_AreToldTogether()
    {
        List<ConfigurationError> errors = [];

        Assert.Null(DatabaseLinkParser.Parse(Database("bad name!", ("test", """{"server":"a"}""")), Catalog, errors));

        Assert.Equal(
            [("Database.Credential", StationCodes.StationConnectionNameInvalid), ("Database.Test", FieldCodes.SectionUnreadable)],
            errors.Select(error => (error.Path, error.Code)).Order());
    }

    // What a draft writes for the PLC's address, and the machine it names, is
    // read by the piece of its one section, valid or not; a part that names
    // no section a piece reads, or two, gives nothing. Risk: a list of drafts
    // showing an address from a section no station would use.
    [Fact]
    public void WhatADraftWrites_IsReadFromItsOneKnownSection()
    {
        Assert.Equal("", PlcLinkParser.AddressWritten(Part(("test", """{"host":""}""")), Catalog));

        Assert.Null(PlcLinkParser.AddressWritten(Part(("modbus", """{"host":"a"}""")), Catalog));
        Assert.Null(PlcLinkParser.AddressWritten(Part(("test", """{"host":"a"}"""), ("silent", """{"host":"b"}""")), Catalog));

        Assert.Equal("a", PlcLinkParser.HostWritten(Part(("test", """{"host":"test://a"}""")), Catalog));
        Assert.Null(PlcLinkParser.HostWritten(Part(("modbus", """{"host":"a"}""")), Catalog));
    }

    // A section left unset by code that builds a station, holding no JSON at
    // all, is refused as unreadable like any section its record cannot hold,
    // and a draft reads nothing from it. Risk: an exception out of the parser
    // or out of a list of drafts, instead of a finding.
    [Fact]
    public void ASectionHoldingNoJson_IsRefusedAndReadsAsNothing()
    {
        List<ConfigurationError> errors = [];
        Dictionary<string, JsonElement> unset = new() { ["test"] = default };

        Assert.Null(PlcLinkParser.Parse(unset, TestController.Instance, Catalog, errors));
        Assert.Null(PlcLinkParser.AddressWritten(unset, Catalog));

        ConfigurationError refusal = Assert.Single(errors);
        Assert.Equal(("Plc.Test", FieldCodes.SectionUnreadable), (refusal.Path, refusal.Code));
    }

    // A part written back for a comparison names each section a piece reads
    // as the catalog does and writes it as its piece does, and keeps any
    // other as written; a part with two sections apart only by case is kept
    // as written whole, whichever comes first. Risk: two files that say the
    // same compared as different for the case of a key, or a section lost
    // from a comparison.
    [Fact]
    public void APartWrittenBack_NamesAndWritesItsSectionsAsThePiecesDo()
    {
        IReadOnlyDictionary<string, JsonElement> rewritten = PlcLinkParser.Rewritten(Part(("TEST", """{"HOST":"a"}"""), ("modbus", """{"X":1}""")), Catalog);

        Assert.Equal(["modbus", "test"], rewritten.Keys.Order(StringComparer.Ordinal));
        Assert.Equal([("host", "a")], rewritten["test"].EnumerateObject().Select(field => (field.Name, field.Value.GetString())));
        Assert.Equal("""{"X":1}""", rewritten["modbus"].GetRawText());

        foreach ((string first, string second) in new[] { ("TEST", "test"), ("test", "TEST") })
        {
            Assert.Equal(["TEST", "test"], PlcLinkParser.Rewritten(Part((first, "{}"), (second, "{}")), Catalog).Keys.Order(StringComparer.Ordinal));
        }
    }

    // The database part is written back as the plc part is, its credential
    // kept, and one without sections stays as it is. Risk: two files that say
    // the same database compared as different for the case of a key, or a
    // comparison failing on a draft without sections.
    [Fact]
    public void ADatabasePartWrittenBack_KeepsItsCredential_AndOneWithoutSectionsStaysAsItIs()
    {
        DatabaseConfig rewritten = DatabaseLinkParser.Rewritten(Database("Db", ("TEST", "{}")), Catalog);

        Assert.Equal("Db", rewritten.Credential);
        Assert.Equal(["test"], rewritten.Sections!.Keys);

        DatabaseConfig bare = new("Db");
        Assert.Same(bare, DatabaseLinkParser.Rewritten(bare, Catalog));
    }

    // A piece that reads nothing of its section and puts no reason in the
    // errors fails loudly; the "plc" and the "database" parts both read their
    // section through this one rule. Risk: a station refused with no reason
    // given, or let through with no connection to its PLC or its database.
    [Fact]
    public void APieceReadingNothingWithoutAReason_Throws()
    {
        Assert.Throws<InvalidOperationException>(() => LinkSection.Read(new MutePiece(), default, "Plc.Mute", []));
    }

    private static DatabaseConfig Database(string? credential, params (string Name, string Json)[] sections) =>
        new(credential) { Sections = Part(sections) };

    private static Dictionary<string, JsonElement> Part(params (string Name, string Json)[] sections) =>
        sections.ToDictionary(section => section.Name, section => JsonElement.Parse(section.Json));

    // A piece that reads nothing and says nothing, as no piece may.
    private sealed class MutePiece : ISectionPiece<object>
    {
        public string Name => "mute";

        public string Label => Name;

        public string Title => Name;

        public IReadOnlyList<string> Codes { get; } = [];

        public object? Parse(JsonElement section, string path, List<ConfigurationError> errors) => null;

        public JsonElement Rewritten(JsonElement section) => section;
    }

    private static (string, string, int) Single(List<ConfigurationError> errors)
    {
        ConfigurationError error = Assert.Single(errors);
        return (error.Path, error.Code, (int)error.Values!["count"]);
    }
}
