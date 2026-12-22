using System.Diagnostics;

namespace DataRelay.Engine.Secrets;

// A value that must never show up in a log line, an exception message or an
// audit record. Reading it takes a deliberate call to Reveal, and everything
// that formats objects for display sees three asterisks instead.
[DebuggerDisplay("***")]
public sealed class Secret
{
    [DebuggerBrowsable(DebuggerBrowsableState.Never)]
    private readonly string _value;

    public Secret(string value)
    {
        ArgumentException.ThrowIfNullOrEmpty(value);
        _value = value;
    }

    public string Reveal()
    {
        return _value;
    }

    public override string ToString()
    {
        return "***";
    }
}
