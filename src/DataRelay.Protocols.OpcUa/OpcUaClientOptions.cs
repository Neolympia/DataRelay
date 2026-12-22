namespace DataRelay.Protocols.OpcUa;

// Process-wide settings for the OPC UA client side. PkiRoot holds the
// engine's own certificate and the trusted/rejected stores: a PLC seen for the
// first time lands in rejected/ and an operator moves it to trusted/ by hand,
// which is deliberate - nothing here ever trusts a certificate on its own.
public sealed record OpcUaClientOptions(string PkiRoot);
