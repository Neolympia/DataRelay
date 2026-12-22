namespace DataRelay.Engine.Pieces;

// The kind of PLC a station is, as validation needs it: how its tags are
// written and what types they have. It knows no protocol: how the address
// and the value reach the PLC is the protocol's business.
public interface IController : IPiece
{
    // How a tag is written, for a person who wrote one wrong.
    string AddressForm { get; }

    // The address as the engine carries it, or null when the text is not a
    // tag of this controller.
    string? Canonical(string text);

    IPlcTypes Types { get; }

    // The script it runs in the page, as ControllerPage.d.ts beside this file
    // describes it, or null when it has none. The studio serves it as it is,
    // so what only the controller knows of its addresses and of its tool's
    // files never becomes the page's.
    Stream? OpenPage();
}
