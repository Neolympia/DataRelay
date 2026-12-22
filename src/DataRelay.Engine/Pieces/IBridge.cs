namespace DataRelay.Engine.Pieces;

// How one protocol carries one controller's tags: where they are and how
// their values look on its wire. Neither the protocol nor the controller
// knows the other, so the pair is a piece of its own: the catalog lists it,
// a station pairs a controller with a protocol only through one, and the
// protocol is handed its own at the engine's start (ProtocolStart.Bridges).
public interface IBridge
{
    // The protocol it is part of, by its name.
    string Protocol { get; }

    // The controller whose tags it carries, by its name.
    string Controller { get; }

    // The code of every warning a session raises through it (PlcWarning),
    // such as one only the controller's own tools can mend, each with its
    // text on the page.
    IReadOnlyList<string> Warnings { get; }
}
