namespace DataRelay.Engine.Pieces;

// How one probe tells one controller's devices from what it reads: neither
// the probe nor the controller knows the other, so the pair is a piece of its
// own, as a protocol's bridge to a controller is (IBridge). The catalog lists
// it, and the probe is handed its own when it is started (ProbeStart.Bridges).
public interface IProbeBridge
{
    // The probe it is part of, by its name.
    string Probe { get; }

    // The controller whose devices it recognises, by its name.
    string Controller { get; }
}
