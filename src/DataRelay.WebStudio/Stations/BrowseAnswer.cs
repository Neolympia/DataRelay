using DataRelay.Engine.Pieces;

namespace DataRelay.WebStudio.Stations;

// What browsing a node of a station's PLC gave the editor. Detail says why
// the PLC could not be reached, without any credential.
public sealed record BrowseAnswer(BrowseStatus Status, PlcChildren? Children = null, string? Detail = null);
