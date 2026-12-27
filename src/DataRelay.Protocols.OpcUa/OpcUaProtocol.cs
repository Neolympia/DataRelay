using System.Text.Json;
using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;
using DataRelay.Engine.Validation;
using Microsoft.Extensions.Logging;

namespace DataRelay.Protocols.OpcUa;

// OPC UA as the catalog lists it: the "opcUa" section it reads. At the
// engine's start it makes the one client, which RunningOpcUa then works
// with, and reads its bridges as the dialects of the controllers it speaks
// to.
public sealed class OpcUaProtocol : IPlcProtocol
{
    // The client refuses a longer array in a message
    // (TransportQuotas.MaxArrayLength, which the engine leaves at the SDK's
    // default).
    public const int MaxArrayLength = 65535;

    // The one transport an S7-1500 offers, and the only one tried on a PLC:
    // another OPC UA transport would pass validation and fail only when
    // connecting.
    internal const string Scheme = "opc.tcp";

    public string Name => OpcUaLinkConfig.Section;

    public string Label => "piece.opcUa";

    public string Title => "OPC UA";

    public int MostArrayElements => MaxArrayLength;

    // Below 5 ms a read costs more than it gains (measured on the bench, an
    // S7-1500's server: 5 ms did not beat 10); above 50 its subscription is
    // already about as fast, and a short list keeps the PLC's load something
    // an integrator can reason about.
    public IReadOnlyList<int> OverclockIntervals { get; } = [5, 10, 20, 50];

    // The ceiling the session is sized for: this many monitored items sit
    // comfortably inside its one subscription. How many an S7-1500's server
    // takes is not yet confirmed on a controller.
    public int MostWatchedTags => 256;

    // The stack narrates every certificate check at Information level. For
    // every refused socket the transport logs a stack trace, and for every
    // refused certificate the validator logs an error with its values left
    // out, both of which the station already reports as one readable line.
    // The stack's core and client also log under names of their own,
    // "OPC-UA-Core" and the like, which the first floor does not cover.
    public IReadOnlyDictionary<string, LogLevel> LogFloors { get; } = new Dictionary<string, LogLevel>
    {
        ["Opc.Ua"] = LogLevel.Warning,
        ["Opc.Ua.Bindings"] = LogLevel.Critical,
        ["Opc.Ua.CertificateValidationCore"] = LogLevel.Critical,
        ["OPC-UA"] = LogLevel.Warning
    };

    public IReadOnlyList<string> Codes { get; } =
        [OpcUaCodes.EndpointMissing, OpcUaCodes.EndpointNotAbsolute, OpcUaCodes.EndpointScheme, OpcUaCodes.EndpointHost, OpcUaCodes.EndpointZone, OpcUaCodes.SecurityPolicyNone];

    public PlcConnection? Parse(JsonElement section, string path, ErrorList errors)
    {
        if (SectionReader.Read<OpcUaLinkConfig>(section, path, errors) is not { } opcUa)
        {
            return null;
        }

        int before = errors.Total;
        Uri? endpoint = ParseEndpoint(opcUa.EndpointUrl, Address.PathIn(path), errors);

        // The file reads a policy by its name alone, so the only one that can
        // be wrong is the one that does not encrypt.
        if (opcUa.SecurityPolicy == OpcUaSecurityPolicy.None)
        {
            errors.Add(new ConfigurationError(
                Policy.PathIn(path),
                OpcUaCodes.SecurityPolicyNone,
                "An unsecured PLC connection is not allowed; choose Basic256Sha256, Aes128Sha256RsaOaep or Aes256Sha256RsaPss."));
        }

        return errors.Total > before ? null : new OpcUaConnection(endpoint!, opcUa.SecurityPolicy);
    }

    public string? AddressWritten(JsonElement section) => SectionReader.Peek<OpcUaLinkConfig>(section)?.EndpointUrl;

    // An IPv6 address is given without its brackets, as it is resolved.
    public string? HostWritten(JsonElement section) =>
        AddressWritten(section) is { } written
            && Uri.TryCreate(OpcUaAddress.Completed(written), UriKind.Absolute, out Uri? endpoint)
            && endpoint.DnsSafeHost is { Length: > 0 } host
            ? host
            : null;

    public JsonElement Rewritten(JsonElement section) => SectionReader.Rewritten<OpcUaLinkConfig>(section);

    public SectionField Address { get; } = new("endpointUrl", "piece.opcUa.endpointUrl", "piece.opcUa.endpointUrlHint", [], string.Empty);

    // A policy is offered only if it encrypts, strongest first; one left out
    // of the file reads as None, which validation refuses.
    public IReadOnlyList<SectionField> Fields { get; } = [Policy];

    internal static readonly SectionField Policy = new(
        "securityPolicy",
        "piece.opcUa.securityPolicy",
        "piece.opcUa.securityPolicyHint",
        [.. OpcUaPolicies.Protection.Keys.Select(policy => policy.ToString())],
        nameof(OpcUaSecurityPolicy.None),
        OpcUaPolicies.Protection.ToDictionary(pair => pair.Key.ToString(), pair => pair.Value));

    // The policy every S7-1500 server offers, for a station made without
    // asking its PLC which it offers.
    public JsonElement NewSection(string address) =>
        StationConfigJson.Section(new OpcUaLinkConfig(OpcUaAddress.Completed(address), OpcUaSecurityPolicy.Basic256Sha256));

    // A section whose address needs nothing stays as written, so a save that
    // does not touch the PLC changes nothing of it.
    public JsonElement Completed(JsonElement section) =>
        SectionReader.Peek<OpcUaLinkConfig>(section) is { EndpointUrl: { } typed } read && OpcUaAddress.Completed(typed) is var held && held != typed
            ? StationConfigJson.Section(read with { EndpointUrl = held })
            : section;

    // The client's keys open only under a password drawn from the data key,
    // so a key that will not open stops the start: no station could connect.
    public async Task<IPreparedProtocol> PrepareAsync(ProtocolStart start, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(start);

        Secret keyPassword = start.Secrets.PasswordFor(OpcUaClient.KeyPasswordUse);
#pragma warning disable CA2000 // Owned by the prepared protocol from here on
        OpcUaClient client = await OpcUaClient.CreateAsync(new OpcUaClientOptions(start.Folder), keyPassword, start.Logging, ct);
#pragma warning restore CA2000
        return new PreparedOpcUa(this, client, new OpcUaDialects(start.Bridges));
    }

    // Its own keys and certificates with the mark naming the password they
    // were written under, the PLCs' certificates and their issuers, as the
    // SDK lays them out. Without the mark the keys would be set aside as
    // another password's. The certificates the SDK rejected are a record of
    // attempts, not something anybody configured.
    public bool IsKept(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        int slash = path.IndexOf('/', StringComparison.Ordinal);
        return slash < 0
            ? path == KeysOfAnotherPassword.MarkFile
            : KeptFolders.Contains(path[..slash], StringComparer.Ordinal);
    }

    private static readonly IReadOnlyList<string> KeptFolders = [.. KeysOfAnotherPassword.OwnFolders, "trusted", "issuer"];

    // The longest name DNS holds, as it is written: RFC 1035's 255 bytes count
    // two that are not.
    private const int LongestHost = 253;

    private static Uri? ParseEndpoint(string? url, string field, ErrorList errors)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            errors.Add(new ConfigurationError(field, OpcUaCodes.EndpointMissing, "Endpoint URL is missing."));
            return null;
        }

        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? endpoint))
        {
            errors.Add(new ConfigurationError(
                field,
                OpcUaCodes.EndpointNotAbsolute,
                $"'{url}' is not an absolute URL.",
                new Dictionary<string, object> { ["text"] = url }));
            return null;
        }

        if (!endpoint.Scheme.Equals(Scheme, StringComparison.OrdinalIgnoreCase))
        {
            errors.Add(new ConfigurationError(
                field,
                OpcUaCodes.EndpointScheme,
                $"'{endpoint.Scheme}' is not a supported transport; the address must start with {Scheme}://.",
                new Dictionary<string, object> { ["scheme"] = endpoint.Scheme, ["expected"] = Scheme }));
            return null;
        }

        // No resolver takes an empty host or one longer than a DNS name, and
        // a user name before the host, which the client never uses, passes
        // for the host at a glance: "opc.tcp://10.0.0.5@elsewhere".
        if (endpoint.DnsSafeHost.Length is 0 or > LongestHost || endpoint.UserInfo.Length > 0)
        {
            errors.Add(new ConfigurationError(
                field,
                OpcUaCodes.EndpointHost,
                $"After {Scheme}:// the address must give the PLC's host, at most {LongestHost} characters long, with no user name before it.",
                new Dictionary<string, object> { ["expected"] = Scheme, ["max"] = LongestHost }));
            return null;
        }

        // The client puts the file's host in place of the one the PLC
        // announces, and a host keeps no zone, so an address that needs one
        // could never connect.
        if (endpoint.HostNameType == UriHostNameType.IPv6 && endpoint.DnsSafeHost.Contains('%', StringComparison.Ordinal))
        {
            errors.Add(new ConfigurationError(
                field,
                OpcUaCodes.EndpointZone,
                $"The zone in '{endpoint.DnsSafeHost}' names a network interface, which a PLC's address cannot carry; give a global or unique local address.",
                new Dictionary<string, object> { ["host"] = endpoint.DnsSafeHost }));
            return null;
        }

        return endpoint;
    }
}
