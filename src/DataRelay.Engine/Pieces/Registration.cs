namespace DataRelay.Engine.Pieces;

// Pieces are told apart by name in the catalog: two of one name would leave
// a station to whichever came first, by the order of registration, so they
// are refused at once, as is a piece with no name. A bridge pairs a
// controller with another piece by their names, so it is refused when it
// names one the catalog lacks, which would offer a pair no station or device
// can be made for, and when two bridge one pair, which would leave it to
// whichever came first.
internal static class Registration
{
    public static void Named<T>(IReadOnlyList<T> pieces, string what, string paramName, StringComparer comparer)
        where T : IPiece
    {
        if (pieces.FirstOrDefault(piece => string.IsNullOrWhiteSpace(piece.Name)) is { } unnamed)
        {
            throw new ArgumentException($"A {what.ToLowerInvariant()} ({unnamed.GetType().Name}) has no name.", paramName);
        }

        if (pieces.GroupBy(piece => piece.Name, comparer).FirstOrDefault(named => named.Count() > 1) is { } twice)
        {
            throw new ArgumentException($"{what} '{twice.Key}' is registered twice.", paramName);
        }
    }

    // Each bridge as the pair it names, the other piece first; where says
    // how a message names that piece, as "over protocol".
    public static void Bridged(
        IEnumerable<(string Piece, string Controller)> pairs,
        IEnumerable<IPiece> pieces,
        IEnumerable<IController> controllers,
        string where,
        string paramName)
    {
        foreach ((string piece, string controller) in pairs)
        {
            if (!pieces.Any(registered => registered.Name == piece) || !controllers.Any(registered => registered.Name == controller))
            {
                throw new ArgumentException($"The bridge of controller '{controller}' {where} '{piece}' names a piece that is not registered.", paramName);
            }
        }

        if (pairs.GroupBy(pair => pair).FirstOrDefault(pair => pair.Count() > 1) is { } twice)
        {
            throw new ArgumentException($"The bridge of controller '{twice.Key.Controller}' {where} '{twice.Key.Piece}' is registered twice.", paramName);
        }
    }
}
