using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace DataRelay.Probes.Snmp.Tests;

// An SNMP v1 agent on a loopback port, for the tests: it answers each
// request as Answer says, by default from a table of values as RFC 1157
// does (Get, GetNext, noSuchName with its index), so the probe is tried
// over a real socket. It is no PLC: its values are a recording of one
// (Recordings/), or made up for a rule, and the rules of order are SNMP's.
// Also compiled into the bridges' tests.
internal sealed class TestAgent : IDisposable
{
    private readonly UdpClient _udp = new(new IPEndPoint(IPAddress.Loopback, 0));
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    private int _requests;

    public TestAgent(SortedDictionary<Oid, (byte Tag, byte[] Value)> values)
        : this(request => [Answer(values, request)])
    {
    }

    // Answer gives the datagrams sent back to a request, in order: none for
    // an agent that keeps silent.
    public TestAgent(Func<TestRequest, byte[][]> answer)
    {
        _loop = Task.Run(() => LoopAsync(answer));
    }

    public int Port => ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;

    public int Requests => Volatile.Read(ref _requests);

    public TestRequest? Last { get; private set; }

    // The values of a file of Recordings/: an OID, a type and a value per
    // line, lines starting with '#' left out.
    public static SortedDictionary<Oid, (byte Tag, byte[] Value)> Load(string name)
    {
        SortedDictionary<Oid, (byte, byte[])> values = [];
        foreach (string line in File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Recordings", name)))
        {
            if (line.StartsWith('#'))
            {
                continue;
            }

            string[] parts = line.Split(' ', 3);
            values[Oid.Parse(parts[0])] = Value(parts[1], parts[2]);
        }

        return values;
    }

    public static (byte Tag, byte[] Value) Value(string type, string value) => type switch
    {
        "str" => (BerTag.OctetString, Encoding.ASCII.GetBytes(value)),
        "hex" => (BerTag.OctetString, Convert.FromHexString(value)),
        "int" => (BerTag.Integer, BerWriter.Integer(int.Parse(value, CultureInfo.InvariantCulture))[2..]),
        "ticks" => (0x43, BerWriter.Integer(int.Parse(value, CultureInfo.InvariantCulture))[2..]),
        "oid" => (BerTag.ObjectIdentifier, BerWriter.ObjectIdentifier(Oid.Parse(value))[2..]),
        _ => throw new ArgumentException($"No type '{type}'.", nameof(type)),
    };

    // An answer to a request, with the bindings, error status and index
    // given.
    public static byte[] Response(TestRequest request, int errorStatus, int errorIndex, IEnumerable<(Oid Oid, byte Tag, byte[] Value)> bindings)
    {
        byte[] list = [.. bindings.SelectMany(binding => BerWriter.Element(BerTag.Sequence, [.. BerWriter.ObjectIdentifier(binding.Oid), .. BerWriter.Element(binding.Tag, binding.Value)]))];
        byte[] body = [.. BerWriter.Integer(request.Id), .. BerWriter.Integer(errorStatus), .. BerWriter.Integer(errorIndex), .. BerWriter.Element(BerTag.Sequence, list)];
        return BerWriter.Element(BerTag.Sequence, [.. BerWriter.Integer(0), .. BerWriter.Element(BerTag.OctetString, Encoding.UTF8.GetBytes(request.Community)), .. BerWriter.Element(BerTag.GetResponse, body)]);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _udp.Dispose();
        try
        {
            _loop.GetAwaiter().GetResult();
        }
        catch (Exception stopped) when (stopped is OperationCanceledException or ObjectDisposedException or SocketException)
        {
        }

        _stop.Dispose();
    }

    private static byte[] Answer(SortedDictionary<Oid, (byte Tag, byte[] Value)> values, TestRequest request)
    {
        List<(Oid, byte, byte[])> bindings = [];
        for (int i = 0; i < request.Oids.Count; i++)
        {
            Oid asked = request.Oids[i];
            Oid? found = request.Pdu == BerTag.GetRequest
                ? values.ContainsKey(asked) ? asked : null
                : values.Keys.FirstOrDefault(oid => oid.CompareTo(asked) > 0);
            if (found is null)
            {
                return Response(request, SnmpResponse.NoSuchName, i + 1, request.Oids.Select(oid => (oid, BerTag.Null, Array.Empty<byte>())));
            }

            bindings.Add((found, values[found].Tag, values[found].Value));
        }

        return Response(request, SnmpResponse.NoError, 0, bindings);
    }

    private async Task LoopAsync(Func<TestRequest, byte[][]> answer)
    {
        while (!_stop.IsCancellationRequested)
        {
            UdpReceiveResult received = await _udp.ReceiveAsync(_stop.Token);
            Interlocked.Increment(ref _requests);
            TestRequest request = TestRequest.Read(received.Buffer);
            Last = request;
            foreach (byte[] datagram in answer(request))
            {
                await _udp.SendAsync(datagram, received.RemoteEndPoint, _stop.Token);
            }
        }
    }
}
