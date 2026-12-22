using System.Globalization;
using DataRelay.Controllers.Siemens;
using DataRelay.Engine.Pieces;
using Opc.Ua;

namespace DataRelay.Protocols.OpcUa.Siemens;

// Finds the length an S7 STRING or WSTRING declares without changing it. An
// S7-1500 checks a written value's length against the declared one first:
// a longer value is refused with BadOutOfRange, and one that fits is then
// refused with BadIndexRangeNoData when the write's index range lies past
// every character the variable holds. Each probe is such a write. The first
// is one character longer than the type allows, to prove the PLC checks the
// length at all; then the length is halved down to the declared one, so a
// STRING takes at most 9 probes and a WSTRING 15. Any other answer stops the
// search; one that is not Bad means the PLC wrote, and nothing more is sent.
internal static class S7StringLength
{
    // Past the last character of the longest WSTRING. A range that lands on
    // characters the variable holds is written, refused or not by length.
    public static readonly string ProbeRange = (SiemensTypes.MaxWStringLength + 1).ToString(CultureInfo.InvariantCulture);

    public static async Task<PlcBrowse> FindAsync(int ceiling, Func<int, CancellationToken, Task<StatusCode>> probe, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(probe);

        int probes = 1;
        StatusCode beyond = await probe(ceiling + 1, ct);
        if (beyond != StatusCodes.BadOutOfRange)
        {
            return Stopped(beyond, ceiling + 1, probes);
        }

        // What fits is known to fit; nothing above top does.
        int fits = 0;
        int top = ceiling;
        while (fits < top)
        {
            int length = fits + ((top - fits + 1) / 2);
            probes++;
            StatusCode answer = await probe(length, ct);
            if (answer == StatusCodes.BadIndexRangeNoData)
            {
                fits = length;
            }
            else if (answer == StatusCodes.BadOutOfRange)
            {
                top = length - 1;
            }
            else
            {
                return Stopped(answer, length, probes);
            }
        }

        return new PlcStringLength(fits, probes);
    }

    private static PlcLengthUnknown Stopped(StatusCode answer, int length, int probes) => new(
        StatusCode.IsBad(answer) ? PlcLengthFailure.Unanswered : PlcLengthFailure.Written,
        $"{answer.SymbolicId ?? answer.ToString()} to a value of {length} characters",
        probes);
}
