using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;

namespace DataRelay.Engine.Hosting;

// A piece's passwords, drawn from the data key it is handed, which the piece
// never sees. Each use is the piece's own (UseOf), so two pieces asking for
// the same use never share a password, and none can ask for another's.
public sealed class SealedPieceSecrets(DataSeal seal, IPiece piece) : IPieceSecrets
{
    public Secret PasswordFor(string use) =>
        seal.PasswordFor(UseOf(piece.Name, use))
        ?? throw new DataKeyUnavailableException($"The data key does not open, so what {piece.Name} keeps under its password for {use} cannot be opened either.");

    // The use the data key's password is drawn for, a piece's name before it.
    public static string UseOf(string piece, string use)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(piece);
        ArgumentException.ThrowIfNullOrWhiteSpace(use);
        return $"{piece}: {use}";
    }
}
