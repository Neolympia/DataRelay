namespace DataRelay.Probes.Profinet;

// An answer to a lookup: where the next entry is, CmHandle.None when there
// is none, and who the device says it is, null when the entry does not say.
internal sealed record CmAnswer(CmHandle Next, ProfinetDevice? Device);
