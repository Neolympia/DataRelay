namespace DataRelay.Engine.Pieces;

// What every piece of the catalog is: the one name it goes by, in the
// station file, in a kept credential and wherever the engine picks it, the
// label a person is shown, since the name is written for the file, and the
// codes its own errors carry. A second name for the same piece would let the
// two drift apart.
public interface IPiece
{
    // As the station file writes it: a controller's is the value of
    // "controller", told apart by case; a protocol's or a provider's the key
    // of the section it reads, which the file names whatever its case.
    string Name { get; }

    // The key of its text on the page.
    string Label { get; }

    // That text in English, for what the server and the terminal write.
    string Title { get; }

    // Every code its own errors carry, each with its text on the page.
    IReadOnlyList<string> Codes { get; }
}
