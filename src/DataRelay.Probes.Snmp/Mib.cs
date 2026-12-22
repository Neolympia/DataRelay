namespace DataRelay.Probes.Snmp;

// The objects the probe reads: MIB-II's system group and interfaces table
// (RFC 1213) and LLDP's local system and neighbours (IEEE 802.1AB,
// LLDP-MIB), the ones an S7-1500 answers (the recordings of a 1515F).
internal static class Mib
{
    public static readonly Oid SysDescr = Oid.Parse("1.3.6.1.2.1.1.1.0");
    public static readonly Oid SysName = Oid.Parse("1.3.6.1.2.1.1.5.0");

    public static readonly Oid IfDescr = Oid.Parse("1.3.6.1.2.1.2.2.1.2");
    public static readonly Oid IfPhysAddress = Oid.Parse("1.3.6.1.2.1.2.2.1.6");

    // The local ports, by their number.
    public static readonly Oid LocPortId = Oid.Parse("1.0.8802.1.1.2.1.3.7.1.3");
    public static readonly Oid LocPortDesc = Oid.Parse("1.0.8802.1.1.2.1.3.7.1.4");

    // The agent's own addresses, by subtype, length and address; each names
    // the interface it is on.
    public static readonly Oid LocManAddrIfSubtype = Oid.Parse("1.0.8802.1.1.2.1.3.8.1.4");
    public static readonly Oid LocManAddrIfId = Oid.Parse("1.0.8802.1.1.2.1.3.8.1.5");

    // The neighbours, by time mark, local port and index.
    public static readonly Oid RemChassisIdSubtype = Oid.Parse("1.0.8802.1.1.2.1.4.1.1.4");
    public static readonly Oid RemChassisId = Oid.Parse("1.0.8802.1.1.2.1.4.1.1.5");
    public static readonly Oid RemPortId = Oid.Parse("1.0.8802.1.1.2.1.4.1.1.7");
    public static readonly Oid RemPortDesc = Oid.Parse("1.0.8802.1.1.2.1.4.1.1.8");
    public static readonly Oid RemSysName = Oid.Parse("1.0.8802.1.1.2.1.4.1.1.9");
    public static readonly Oid RemSysDesc = Oid.Parse("1.0.8802.1.1.2.1.4.1.1.10");

    // The neighbours' addresses, by their row's index, then subtype, length
    // and address.
    public static readonly Oid RemManAddrIfSubtype = Oid.Parse("1.0.8802.1.1.2.1.4.2.1.3");

    // Values of the LLDP-MIB's enumerations.
    public const int IfIndex = 2;
    public const int ChassisMac = 4;
    public const int AddressIpV4 = 1;
}
