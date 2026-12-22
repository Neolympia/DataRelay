namespace DataRelay.Probes.Snmp;

// One object of an answer: its identifier, the tag of its value and the
// value's bytes, at most SnmpMessage.MostValueBytes of them.
internal sealed record SnmpBinding(Oid Oid, byte Tag, byte[] Value)
{
    // A whole number, when the value is an integer that fits in 32 bits.
    public int? Number => Tag == BerTag.Integer && Value.Length is > 0 and <= 4 ? BerReader.Integer(Value) : null;
}
