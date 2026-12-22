using DataRelay.Engine.Pieces;

namespace DataRelay.Probes.Profinet;

// How the PROFINET probe tells one controller's devices from what answers:
// which ids and order numbers are its devices' is the maker's. It is the
// probe's bridge to that controller, in the catalog; the probe asks every
// bridge it was started with about every device that answers.
public interface IProfinetBridge : IProbeBridge
{
    // The device, when it is one of this controller's that a station can be
    // made of, with Address and Mac left null, which the probe fills as
    // far as it learns them. Null for anything else, the controller's own
    // peripherals included.
    FoundDevice? Recognise(ProfinetDevice device);
}
