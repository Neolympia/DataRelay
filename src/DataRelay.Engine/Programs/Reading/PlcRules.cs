using DataRelay.Engine.Pieces;

namespace DataRelay.Engine.Programs.Reading;

// What the blocks learn of their tags from the station's "plc" part: how its
// controller writes an address and a type, and from its protocol how many
// elements of an array one message carries and which Overclock intervals it
// reads at. A station whose part names no protocol has those unread, and its
// blocks are still checked for everything else; the part's own error says
// why.
internal sealed class PlcRules
{
    // The protocol's MostArrayElements and OverclockIntervals, both null
    // while no protocol is known.
    public PlcRules(IController controller, int? mostArrayElements, IReadOnlyList<int>? overclockIntervals)
    {
        ArgumentNullException.ThrowIfNull(controller);
        Controller = controller;
        MostArrayElements = mostArrayElements;
        OverclockIntervals = overclockIntervals;
    }

    public IController Controller { get; }

    // Null while no protocol is known.
    public int? MostArrayElements { get; }

    // The highest Start: with the most elements, the last index is still an
    // int, so the range never wraps.
    public int? MostArrayStart => int.MaxValue - MostArrayElements + 1;

    // Null while no protocol is known.
    public IReadOnlyList<int>? OverclockIntervals { get; }
}
