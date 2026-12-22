namespace DataRelay.WebStudio.Common;

// Marks a route under the API that the page loads with import(), which sends
// no header of its own: StudioRequestsOnly lets it through without one.
public sealed class ImportedByThePage;
