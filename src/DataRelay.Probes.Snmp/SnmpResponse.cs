namespace DataRelay.Probes.Snmp;

// An agent's answer to one request. ErrorIndex counts the bindings asked
// from 1, and names the one ErrorStatus is about.
internal sealed record SnmpResponse(int RequestId, int ErrorStatus, int ErrorIndex, IReadOnlyList<SnmpBinding> Bindings)
{
    public const int NoError = 0;

    // The answer was too long for the agent to send.
    public const int TooBig = 1;

    // In version 1, an object the agent does not hold, or, for a GetNext,
    // none after the one asked.
    public const int NoSuchName = 2;
}
