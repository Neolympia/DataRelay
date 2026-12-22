namespace DataRelay.Probes.Snmp;

// The tags of SNMP's BER (RFC 1157, RFC 3416) the probe reads or writes.
internal static class BerTag
{
    public const byte Integer = 0x02;
    public const byte OctetString = 0x04;
    public const byte Null = 0x05;
    public const byte ObjectIdentifier = 0x06;
    public const byte Sequence = 0x30;
    public const byte GetRequest = 0xA0;
    public const byte GetNextRequest = 0xA1;
    public const byte GetResponse = 0xA2;
}
