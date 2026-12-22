namespace DataRelay.Engine.Configuration;

// One of a station's two parts made of a piece's section, "plc" and
// "database": where it is and how its three ways of naming no piece read.
// One code per sentence, so each part has its own.
internal sealed record LinkPart(
    string Path,
    string MissingCode,
    Func<string, string> Missing,
    string ManyCode,
    Func<int, string> Many,
    string UnknownCode,
    Func<string, string> Unknown);
