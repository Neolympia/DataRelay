using DataRelay.Engine.Pieces;

namespace DataRelay.Controllers.Siemens;

// An S7-1500 as its own programming tool, TIA Portal, describes it.
public sealed class SiemensController : IController
{
    public static readonly SiemensController Instance = new();

    private SiemensController()
    {
    }

    public string Name => "Siemens";

    public string Label => "piece.siemens";

    public string Title => "Siemens";

    // Its addresses are refused with the engine's codes, which name the
    // controller; a type it does not have, with its own.
    public IReadOnlyList<string> Codes => [SiemensTypes.TypeUnknown, SiemensTypes.TypeCase];

    public string AddressForm => "DataBlock.Member";

    public string? Canonical(string text) => SiemensAddress.Canonical(text);

    public IPlcTypes Types => SiemensTypes.Instance;

    public Stream? OpenPage() => typeof(SiemensController).Assembly.GetManifestResourceStream(PageResource);

    // As the project file names it.
    internal const string PageResource = "DataRelay.Controllers.Siemens.page.js";
}
