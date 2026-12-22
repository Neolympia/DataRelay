using System.Text.Json;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Validation;

namespace DataRelay.Engine.Configuration;

// The one section of a station's "plc" or "database" part, and the piece of
// the catalog it names. A section is named as a property is, so its name is
// read whatever its case, as the rest of the file is; two sections are
// refused rather than one chosen by its order in the file. Its path is the
// part's and the piece's name, with a capital, the way every path names a
// key of the file.
internal static class LinkSection
{
    public static (T Piece, JsonElement Section, string Path)? Pick<T>(
        IReadOnlyDictionary<string, JsonElement>? sections,
        IReadOnlyList<T> pieces,
        LinkPart part,
        List<ConfigurationError> errors)
        where T : class, ISectionPiece<object>
    {
        if (sections is null || sections.Count == 0)
        {
            string names = string.Join(", ", pieces.Select(piece => $"\"{piece.Name}\""));
            errors.Add(new ConfigurationError(
                part.Path,
                part.MissingCode,
                part.Missing(names),
                new Dictionary<string, object> { ["sections"] = names }));
            return null;
        }

        if (sections.Count > 1)
        {
            errors.Add(new ConfigurationError(
                part.Path,
                part.ManyCode,
                part.Many(sections.Count),
                new Dictionary<string, object> { ["count"] = sections.Count }));
            return null;
        }

        (string written, JsonElement section) = sections.Single();
        if (Named(pieces, written) is not { } piece)
        {
            errors.Add(new ConfigurationError(
                part.Path,
                part.UnknownCode,
                part.Unknown(written),
                new Dictionary<string, object> { ["text"] = written }));
            return null;
        }

        return (piece, section, PathOf(part, piece));
    }

    // The section and its piece when the part names exactly one the catalog
    // has, for whoever reads a draft without validating it.
    public static (T Piece, JsonElement Section, string Path)? Find<T>(
        IReadOnlyDictionary<string, JsonElement>? sections,
        IReadOnlyList<T> pieces,
        LinkPart part)
        where T : class, ISectionPiece<object> =>
        sections is { Count: 1 } && sections.Single() is var (written, section) && Named(pieces, written) is { } piece
            ? (piece, section, PathOf(part, piece))
            : null;

    // The part with each section a piece reads named as the piece is and
    // written as the piece writes it; any other kept as written. A part with
    // two sections whose names differ only by case is kept as written whole:
    // no name could hold both, and the station is refused for holding two
    // anyway.
    public static Dictionary<string, JsonElement> Rewritten<T>(
        IReadOnlyDictionary<string, JsonElement> sections,
        IReadOnlyList<T> pieces)
        where T : class, ISectionPiece<object>
    {
        if (sections.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() < sections.Count)
        {
            return new(sections, StringComparer.Ordinal);
        }

        return sections.ToDictionary(
            pair => Named(pieces, pair.Key)?.Name ?? pair.Key,
            pair => Named(pieces, pair.Key) is { } piece ? piece.Rewritten(pair.Value) : pair.Value,
            StringComparer.Ordinal);
    }

    // The part with each section a piece reads made what the piece makes of
    // it; any other kept as written.
    public static Dictionary<string, JsonElement> Each<T>(
        IReadOnlyDictionary<string, JsonElement> sections,
        IReadOnlyList<T> pieces,
        Func<T, JsonElement, JsonElement> make)
        where T : class, IPiece =>
        sections.ToDictionary(
            pair => pair.Key,
            pair => Named(pieces, pair.Key) is { } piece ? make(piece, pair.Value) : pair.Value,
            StringComparer.Ordinal);

    // What the piece reads of its section, or null with the reasons in
    // errors. A piece that reads nothing names its reason, or a station would
    // be refused, or reach no PLC or no database, without one.
    public static TConnection? Read<TConnection>(ISectionPiece<TConnection> piece, JsonElement section, string path, List<ConfigurationError> errors)
        where TConnection : class
    {
        int before = errors.Count;
        TConnection? connection = piece.Parse(section, path, errors);
        if (errors.Count > before)
        {
            return null;
        }

        return connection ?? throw new InvalidOperationException($"Piece '{piece.Name}' read nothing of its section and said no reason.");
    }

    public static string PathOf(LinkPart part, IPiece piece) =>
        $"{part.Path}.{char.ToUpperInvariant(piece.Name[0])}{piece.Name[1..]}";

    private static T? Named<T>(IReadOnlyList<T> pieces, string written)
        where T : class, IPiece =>
        pieces.FirstOrDefault(piece => piece.Name.Equals(written, StringComparison.OrdinalIgnoreCase));
}
