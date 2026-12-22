using DataRelay.Contracts;
using DataRelay.Engine.Pieces;
using DataRelay.WebStudio.Common;

namespace DataRelay.WebStudio.Stations;

// The schema of a transaction, for the editor's advanced view to complete and
// check against and for whoever writes transactions by hand: one for each
// controller compiled in, listing its PLC types, and one that names none for
// a station whose controller is not yet chosen. Built once: they only change
// with the code.
public sealed class TransactionSchemas
{
    private readonly Dictionary<string, string> _byController;

    public TransactionSchemas(PieceCatalog catalog)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        Neutral = StationConfigJson.TransactionSchema().ToJsonString();
        _byController = catalog.Controllers.ToDictionary(
            controller => controller.Name,
            controller => StationConfigJson.TransactionSchema([.. controller.Types.All.Select(type => type.Name)]).ToJsonString(),
            StringComparer.Ordinal);
    }

    // For a station that names no controller.
    public string Neutral { get; }

    // The schema for the controller as a station file names it, in its case,
    // or null for one DataRelay does not have.
    public string? Of(string controller) => _byController.GetValueOrDefault(controller);

    public static Reply Unknown(string controller) => Reply.No(
        new Refusal(
            "schema.controllerUnknown",
            $"DataRelay has no controller '{controller}'.",
            new Dictionary<string, object> { ["controller"] = controller }),
        StatusCodes.Status404NotFound);
}
