using System.Text;

namespace DataRelay.Probes.Snmp.Tests;

// A request as the test agent read it. Also compiled into the bridges'
// tests.
internal sealed record TestRequest(string Community, byte Pdu, int Id, IReadOnlyList<Oid> Oids)
{
    public static TestRequest Read(byte[] data)
    {
        var outer = new BerReader(data);
        BerReader message = outer.Enter(BerTag.Sequence);
        message.ReadInteger();
        string community = Encoding.UTF8.GetString(message.Read(BerTag.OctetString));
        byte pdu = message.PeekTag();
        BerReader body = message.Enter(pdu);
        int id = body.ReadInteger();
        body.ReadInteger();
        body.ReadInteger();
        BerReader list = body.Enter(BerTag.Sequence);
        List<Oid> oids = [];
        while (!list.AtEnd)
        {
            BerReader binding = list.Enter(BerTag.Sequence);
            oids.Add(BerReader.DecodeOid(binding.Read(BerTag.ObjectIdentifier)));
        }

        return new TestRequest(community, pdu, id, oids);
    }
}
