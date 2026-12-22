namespace DataRelay.Probes.Profinet;

// Where a lookup stands in the device's entries, as the device gave it: it
// goes back in the next request.
internal readonly record struct CmHandle(uint Attributes, Guid Id)
{
    public static readonly CmHandle None;
}
