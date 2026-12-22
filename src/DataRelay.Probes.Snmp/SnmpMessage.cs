using System.Text;

namespace DataRelay.Probes.Snmp;

// SNMP v1 messages (RFC 1157): a Get or a GetNext of a few objects, and the
// answer to one. Version 1 because an S7-1500 answers it (the recordings of
// a 1515F), and an agent that speaks v2c answers v1 as well; v2c would add
// only bulk reads and 64-bit counters, which a search does not need.
internal static class SnmpMessage
{
    // The value of version 1 in a message.
    private const int Version1 = 0;

    // The most bindings an answer may carry: the probe never asks more than
    // a few objects in one request.
    public const int MostBindings = 16;

    // The most bytes of a value kept: an agent's texts are at most 255
    // (SnmpAdminString, DisplayString), and nothing longer is read.
    public const int MostValueBytes = 255;

    public static byte[] Request(byte pdu, string community, int requestId, IReadOnlyList<Oid> oids)
    {
        byte[] bindings = [.. oids.SelectMany(oid => BerWriter.Element(BerTag.Sequence, [.. BerWriter.ObjectIdentifier(oid), .. BerWriter.Element(BerTag.Null, [])]))];
        byte[] body = [.. BerWriter.Integer(requestId), .. BerWriter.Integer(0), .. BerWriter.Integer(0), .. BerWriter.Element(BerTag.Sequence, bindings)];
        byte[] message = [.. BerWriter.Integer(Version1), .. BerWriter.Element(BerTag.OctetString, Encoding.UTF8.GetBytes(community)), .. BerWriter.Element(pdu, body)];
        return BerWriter.Element(BerTag.Sequence, message);
    }

    // An answer, or a FormatException when the bytes are not one.
    public static SnmpResponse Response(ReadOnlySpan<byte> data)
    {
        var outer = new BerReader(data);
        BerReader message = outer.Enter(BerTag.Sequence);
        if (message.ReadInteger() != Version1)
        {
            throw new FormatException("An answer of another version.");
        }

        message.Read(BerTag.OctetString);
        BerReader pdu = message.Enter(BerTag.GetResponse);
        int requestId = pdu.ReadInteger();
        int errorStatus = pdu.ReadInteger();
        int errorIndex = pdu.ReadInteger();
        BerReader list = pdu.Enter(BerTag.Sequence);
        List<SnmpBinding> bindings = [];
        while (!list.AtEnd)
        {
            if (bindings.Count == MostBindings)
            {
                throw new FormatException("An answer of more bindings than asked.");
            }

            BerReader binding = list.Enter(BerTag.Sequence);
            Oid oid = BerReader.DecodeOid(binding.Read(BerTag.ObjectIdentifier));
            ReadOnlySpan<byte> value = binding.Read(out byte tag);
            bindings.Add(new SnmpBinding(oid, tag, value[..Math.Min(value.Length, MostValueBytes)].ToArray()));
        }

        return new SnmpResponse(requestId, errorStatus, errorIndex, bindings);
    }
}
