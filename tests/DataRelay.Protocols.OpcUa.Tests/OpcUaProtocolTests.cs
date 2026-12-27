using System.Collections.Concurrent;
using System.Reflection;
using System.Text.Json;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Opc.Ua;
using Opc.Ua.Client;
using Xunit;

namespace DataRelay.Protocols.OpcUa.Tests;

// The "opcUa" section, as the protocol reads it.
public sealed class OpcUaProtocolTests
{
    private static readonly OpcUaProtocol Protocol = new();

    // Each invalid section the protocol gives is refused with at least one
    // error, every one a code the protocol lists or the section refused as
    // unreadable, and between them they make every code it lists. Risk: an
    // invalid section accepted, a code the page has no text for, or a code
    // listed that nothing makes.
    [Fact]
    public void EveryInvalidSection_IsRefusedWithTheProtocolsCodes()
    {
        HashSet<string> made = [];
        foreach (string written in OpcUaInvalidSections.All)
        {
            ErrorList errors = [];

            Assert.Null(Protocol.Parse(Section(written), "Plc.OpcUa", errors));

            Assert.NotEmpty(errors);
            Assert.All(errors, error => Assert.Contains(error.Code, Protocol.Codes.Append(FieldCodes.SectionUnreadable)));
            made.UnionWith(errors.Select(error => error.Code));
        }

        Assert.Superset(Protocol.Codes.ToHashSet(), made);
    }

    // Every category the OPC UA stack logs under has a floor of Warning or
    // above, so below it nothing of the stack reaches the process logs: it
    // writes addresses and names the aliases do not know. Tried with the
    // categories asked for by a client made on a new PKI folder, and by a
    // connection refused, a subscription and its monitored item. Risk: a
    // part of the stack logging under a name no floor covers, and the plant's
    // names in the logs of whoever turns the level down.
    [Fact]
    public async Task EveryCategoryOfTheStack_HasALogFloor()
    {
        string root = Directory.CreateTempSubdirectory("datarelay-log-floors-").FullName;
        try
        {
            using var loggers = new CategoryRecorder();
            using (OpcUaClient client = await OpcUaClient.CreateAsync(new OpcUaClientOptions(root), new Secret("a password"), loggers, TestContext.Current.CancellationToken))
            {
                await Assert.ThrowsAsync<ServiceResultException>(() => DiscoveryClient.CreateAsync(
                    new Uri("opc.tcp://127.0.0.1:1"), EndpointConfiguration.Create(client.Configuration), client.Telemetry, ct: TestContext.Current.CancellationToken));
                using var subscription = new Subscription(client.Telemetry, new SubscriptionOptions());
                subscription.AddItem(new MonitoredItem(client.Telemetry, new MonitoredItemOptions()));
            }

            string[] ofTheStack = [.. loggers.Categories.Where(category => !category.StartsWith("DataRelay.", StringComparison.Ordinal))];
            Assert.Contains("OPC-UA-Client", ofTheStack);
            Assert.All(ofTheStack, category => Assert.Contains(
                Protocol.LogFloors,
                floor => category.StartsWith(floor.Key, StringComparison.OrdinalIgnoreCase) && floor.Value >= LogLevel.Warning));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private sealed class CategoryRecorder : ILoggerFactory
    {
        private readonly ConcurrentDictionary<string, bool> _categories = new(StringComparer.Ordinal);

        public ICollection<string> Categories => _categories.Keys;

        public ILogger CreateLogger(string categoryName)
        {
            _categories[categoryName] = true;
            return NullLogger.Instance;
        }

        public void AddProvider(ILoggerProvider provider) => throw new NotSupportedException();

        public void Dispose()
        {
        }
    }

    // A new station's section holds the address the person typed and the
    // policy every S7-1500 offers, and reads back as that connection. Risk:
    // a new station that the editor shows as broken before anyone touched
    // it, or one that would connect unencrypted.
    [Fact]
    public void ANewSection_ReadsBackAsTheAddressTypedWithAPolicyThatEncrypts()
    {
        ErrorList errors = [];

        PlcConnection? connection = Protocol.Parse(Protocol.NewSection("opc.tcp://plc:4840"), "Plc.OpcUa", errors);

        Assert.Empty(errors);
        Assert.Equal(new OpcUaConnection(new Uri("opc.tcp://plc:4840"), OpcUaSecurityPolicy.Basic256Sha256), connection);
        Assert.Equal("opc.tcp://plc:4840", Protocol.AddressWritten(Protocol.NewSection("opc.tcp://plc:4840")));
    }

    // An address typed bare, with or without a port and a path, is completed
    // with the one transport the engine speaks and, without a port or with a
    // colon and no port, OPC UA's own, 4840, placed before the path; a port,
    // a path or a full endpoint that was given is kept; an IPv6 address typed
    // without brackets is all address and is bracketed, its zone and a
    // prefix length with it, which the URL then leaves out; a port that is not a number, unclosed brackets
    // or a missing host stay as typed for validation to name; nothing stays nothing. Risk: a new station that
    // cannot connect because only an address was typed, a port written after
    // the path, a gateway's own port overwritten, the last group of an IPv6
    // address taken for a port, or a wrong address made into one that passes.
    [Theory]
    [InlineData(" 10.0.5.12 ", "opc.tcp://10.0.5.12:4840")]
    [InlineData("plc-line3", "opc.tcp://plc-line3:4840")]
    [InlineData("fd00::5", "opc.tcp://[fd00::5]:4840")]
    [InlineData("::1", "opc.tcp://[::1]:4840")]
    [InlineData("2001:db8::1", "opc.tcp://[2001:db8::1]:4840")]
    [InlineData("[fd00::5]", "opc.tcp://[fd00::5]:4840")]
    [InlineData("[fd00::5]:4841", "opc.tcp://[fd00::5]:4841")]
    [InlineData("10.0.5.12:4841", "opc.tcp://10.0.5.12:4841")]
    [InlineData("10.0.5.12:", "opc.tcp://10.0.5.12:4840")]
    [InlineData("[fd00::5]:", "opc.tcp://[fd00::5]:4840")]
    [InlineData("gateway/Kepware", "opc.tcp://gateway:4840/Kepware")]
    [InlineData("gateway:49320/Kepware", "opc.tcp://gateway:49320/Kepware")]
    [InlineData("[fd00::5]/ua", "opc.tcp://[fd00::5]:4840/ua")]
    [InlineData("fe80::1%eth0", "opc.tcp://[fe80::1%eth0]:4840")]
    [InlineData("plc:http", "opc.tcp://plc:http")]
    [InlineData("[fd00::5", "opc.tcp://[fd00::5")]
    [InlineData("[::1]:x", "opc.tcp://[::1]:x")]
    [InlineData(":4840", "opc.tcp://:4840")]
    [InlineData("fd00::5/64", "opc.tcp://[fd00::5/64]:4840")]
    [InlineData("opc.tcp://gateway:49320/Kepware", "opc.tcp://gateway:49320/Kepware")]
    [InlineData("http://h", "http://h")]
    [InlineData("  ", "")]
    public void AnAddressTyped_IsCompletedWithTheTransportAndOpcUasPort(string typed, string held)
    {
        Assert.Equal(held, Protocol.AddressWritten(Protocol.NewSection(typed)));
        Assert.Equal(held, Protocol.AddressWritten(Protocol.Completed(Section($$"""{"endpointUrl":"{{typed}}","securityPolicy":"Aes256Sha256RsaPss"}"""))));
    }

    // Completing a section changes its address alone, and leaves as written a
    // section whose address needs nothing or that does not read. Risk: a
    // policy a person chose replaced on save, a section written by hand
    // rewritten by a save that did not touch the PLC, or one lost because it
    // held a field too many.
    [Fact]
    public void CompletingASection_ChangesItsAddressAlone()
    {
        JsonElement completed = Protocol.Completed(Section("""{"endpointUrl":"plc","securityPolicy":"Aes256Sha256RsaPss"}"""));
        JsonElement whole = Section("""{"EndpointUrl":"opc.tcp://plc:4840"}""");
        JsonElement unread = Section("""{"endpointUrl":"plc","port":1}""");

        Assert.Equal("Aes256Sha256RsaPss", completed.GetProperty("securityPolicy").GetString());
        Assert.Equal(whole.GetRawText(), Protocol.Completed(whole).GetRawText());
        Assert.Equal(unread.GetRawText(), Protocol.Completed(unread).GetRawText());
    }

    // The fields offered on the page are the section's: the address, and the
    // policy with every policy that encrypts and none that does not, read as
    // None when the file leaves it out; each field's problems carry the path
    // the page places beside it. Risk: a policy the engine refuses offered,
    // one it accepts missing, or a problem shown away from its field.
    [Fact]
    public void TheFieldsOffered_AreTheSectionsWithThePathsOfTheirProblems()
    {
        ErrorList errors = [];

        Protocol.Parse(Section("""{"securityPolicy":"None"}"""), "Plc.OpcUa", errors);

        SectionField policy = Assert.Single(Protocol.Fields);
        Assert.Equal(
            Enum.GetNames<OpcUaSecurityPolicy>().Where(name => name != "None").Order(StringComparer.Ordinal),
            policy.Choices.Order(StringComparer.Ordinal));
        Assert.Equal("None", policy.Unset);
        Assert.Equal(
            [Protocol.Address.PathIn("Plc.OpcUa"), policy.PathIn("Plc.OpcUa")],
            errors.Select(error => error.Path));
        Assert.Equal(["Plc.OpcUa.EndpointUrl", "Plc.OpcUa.SecurityPolicy"], errors.Select(error => error.Path));
    }

    // The policies are offered strongest first, each with how well it
    // protects the link: Aes256Sha256RsaPss the most, Basic256Sha256 next,
    // Aes128Sha256RsaOaep last. Risk: a weaker policy shown as the strongest,
    // or picked first where the PLC offers a stronger one.
    [Fact]
    public void ThePolicies_AreOfferedStrongestFirstWithTheirProtection()
    {
        SectionField policy = Assert.Single(Protocol.Fields);

        Assert.Equal(["Aes256Sha256RsaPss", "Basic256Sha256", "Aes128Sha256RsaOaep"], policy.Choices);
        Assert.Equal(
            [ProtectionLevel.Highest, ProtectionLevel.High, ProtectionLevel.Standard],
            policy.Choices.Select(choice => policy.Protection![choice]));
    }

    // What a server offers is the policies a station could connect with,
    // strongest first: those of its endpoints that sign and encrypt over
    // opc.tcp, and only policies a station may ask for. Risk: a policy offered
    // whose endpoint only signs, or that the station would refuse, so that the
    // station made with it never connects.
    [Fact]
    public void WhatAServerOffers_IsThePoliciesAStationCouldConnectWith()
    {
        EndpointDescription[] endpoints =
        [
            Endpoint(SecurityPolicies.Basic256Sha256, MessageSecurityMode.SignAndEncrypt),
            Endpoint(SecurityPolicies.Aes256_Sha256_RsaPss, MessageSecurityMode.Sign),
            Endpoint(SecurityPolicies.Aes128_Sha256_RsaOaep, MessageSecurityMode.SignAndEncrypt),
            Endpoint(SecurityPolicies.Basic256, MessageSecurityMode.SignAndEncrypt),
            Endpoint(SecurityPolicies.None, MessageSecurityMode.None),
            Endpoint(SecurityPolicies.Aes256_Sha256_RsaPss, MessageSecurityMode.SignAndEncrypt, "https://plc:443"),
        ];

        Assert.Equal(["Basic256Sha256", "Aes128Sha256RsaOaep"], OpcUaPolicies.Offered(endpoints));
    }

    private static EndpointDescription Endpoint(string policy, MessageSecurityMode mode, string url = "opc.tcp://plc:4840") =>
        new() { EndpointUrl = url, SecurityPolicyUri = policy, SecurityMode = mode };

    // Every field of the section's record is one the protocol offers on the
    // page, the address or another, and it offers none the record lacks.
    // Risk: a field added to the section that the page shows by its name in
    // the file, or a field offered that the protocol does not read.
    [Fact]
    public void EveryFieldOfTheSection_IsOneItOffers()
    {
        string[] offered = [.. Protocol.Fields.Prepend(Protocol.Address).Select(field => char.ToUpperInvariant(field.Key[0]) + field.Key[1..])];

        Assert.Equal(
            typeof(OpcUaLinkConfig).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(property => property.Name).Order(StringComparer.Ordinal),
            offered.Order(StringComparer.Ordinal));
    }

    // A connection names the plant by its endpoint as written and by the
    // machine alone, which the stack's messages quote without the endpoint.
    // Risk: a PLC's host name left visible in the logs.
    [Fact]
    public void AConnectionsNames_AreItsEndpointAndItsMachine()
    {
        var connection = new OpcUaConnection(new Uri("opc.tcp://plc-press4.plant:4840"), OpcUaSecurityPolicy.Basic256Sha256);

        Assert.Equal(["opc.tcp://plc-press4.plant:4840", "plc-press4.plant"], connection.Names);
    }

    // The address of a section is read even when the section is invalid, and
    // a section that does not read gives none. Risk: a list of drafts that
    // fails on one written by hand.
    [Fact]
    public void TheAddressWritten_IsReadFromAnInvalidSectionToo()
    {
        Assert.Equal("http://h", Protocol.AddressWritten(Section("""{"endpointUrl":"http://h","securityPolicy":"None"}""")));
        Assert.Null(Protocol.AddressWritten(Section("""{"endpointUrl":"opc.tcp://h","port":1}""")));
    }

    // The machine an address names is read however the address is written,
    // an IPv6 one without its brackets, and from a draft that holds it as
    // typed; an address that names none gives none. Risk: a PLC a station
    // already reaches offered as free, or a list of devices that fails on a
    // draft.
    [Theory]
    [InlineData("opc.tcp://10.0.0.5:4840", "10.0.0.5")]
    [InlineData("opc.tcp://[fd00::5]:4840/path", "fd00::5")]
    [InlineData("opc.tcp://plc-press4.plant:4840", "plc-press4.plant")]
    [InlineData("10.0.0.5", "10.0.0.5")]
    [InlineData("", null)]
    [InlineData("opc.tcp://", null)]
    public void TheHostWritten_IsTheMachineOfTheAddress(string address, string? host)
    {
        Assert.Equal(host, Protocol.HostWritten(Section($$"""{"endpointUrl":"{{address}}"}""")));
    }

    // The link to a PLC is always signed and encrypted: a section that asks
    // for no security is refused at its policy, whatever else it holds.
    // Risk: a station exchanging the plant's data with its PLC in the clear.
    [Fact]
    public void AnUnsecuredSection_IsRefusedAtItsPolicy()
    {
        ErrorList errors = [];

        Assert.Null(Protocol.Parse(Section("""{"endpointUrl":"opc.tcp://h:4840","securityPolicy":"None"}"""), "Plc.OpcUa", errors));

        ConfigurationError refusal = Assert.Single(errors);
        Assert.Equal(("Plc.OpcUa.SecurityPolicy", OpcUaCodes.SecurityPolicyNone), (refusal.Path, refusal.Code));
    }

    // An endpoint the engine could never connect to is refused at its field:
    // one that is no absolute URL, as an address typed without a host
    // becomes; one on a transport other than opc.tcp, the one an S7-1500 offers and
    // the only one the engine has been tried with; one whose host is empty or
    // longer than any name, or comes after a user name; and an IPv6 address that
    // names its network interface, its zone bare or escaped, since the client
    // puts the file's host in place of the one the PLC announces and a host
    // keeps no zone. Risk: an endpoint that passes validation and fails only
    // when connecting, a host no resolver takes that breaks the list of every
    // station's PLC, or an address approved for the host it seems to name.
    [Theory]
    [InlineData("opc.tcp://:4840", OpcUaCodes.EndpointNotAbsolute)]
    [InlineData("http://plc.local/", OpcUaCodes.EndpointScheme)]
    [InlineData("https://plc.local/", OpcUaCodes.EndpointScheme)]
    [InlineData("opc.wss://plc.local/", OpcUaCodes.EndpointScheme)]
    [InlineData("opc.tcp:///press", OpcUaCodes.EndpointHost)]
    [InlineData("opc.tcp://10.0.0.5:4840@elsewhere.example:4840", OpcUaCodes.EndpointHost)]
    [InlineData("opc.tcp://" + SixtyThree + "." + SixtyThree + "." + SixtyThree + "." + SixtyThree + ".a:4840", OpcUaCodes.EndpointHost)]
    [InlineData("opc.tcp://[fe80::1%eth0]:4840", OpcUaCodes.EndpointZone)]
    [InlineData("opc.tcp://[fe80::1%25eth0]:4840", OpcUaCodes.EndpointZone)]
    public void AnEndpointThatCannotConnect_IsRefusedAtItsField(string url, string code)
    {
        ErrorList errors = [];

        Assert.Null(Protocol.Parse(Section($$"""{"endpointUrl":"{{url}}","securityPolicy":"Basic256Sha256"}"""), "Plc.OpcUa", errors));

        ConfigurationError refusal = Assert.Single(errors);
        Assert.Equal(("Plc.OpcUa.EndpointUrl", code), (refusal.Path, refusal.Code));
    }

    // The longest label of a host's name; four and a letter are past the
    // longest name.
    private const string SixtyThree = "abcdefghijklmnopqrstuvwxyzabcdefghijklmnopqrstuvwxyzabcdefghijk";

    // Of a protocol's folder a snapshot keeps what the engine's identity and
    // the operator's trust are made of: the mark that names the password of
    // the keys, the folders of the engine's own keys and certificates, and
    // what is trusted and the authorities (anything under trusted/ and
    // issuer/), and leaves out the certificates PLCs were refused (rejected/),
    // the keys set aside (set-aside/) and any other file at the root. Risk: a
    // restore that brings back a record of attempts, or loses the trust the
    // operator gave or the keys that the PLCs trust, which each PLC would
    // have to be told again.
    [Theory]
    [InlineData("key-password.id", true)]
    [InlineData("private/DataRelay [abc].pfx", true)]
    [InlineData("certs/DataRelay [abc].der", true)]
    [InlineData("trusted/certs/a.der", true)]
    [InlineData("issuer/certs/b.der", true)]
    [InlineData("issuer/crl/b.crl", true)]
    [InlineData("rejected/certs/a.der", false)]
    [InlineData("rejected/a.der", false)]
    [InlineData("stray.txt", false)]
    [InlineData("trusted", false)]
    [InlineData("set-aside/20261129-101500/private/k.pfx", false)]
    public void WhatIsKept_IsTheIdentityAndTheTrustAlone(string path, bool kept)
    {
        Assert.Equal(kept, Protocol.IsKept(path));
    }

    private static JsonElement Section(string json) => JsonElement.Parse(json);
}
