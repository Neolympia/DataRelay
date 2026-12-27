namespace DataRelay.WebStudio.StartOver;

// A data key replaced, by a key copy's or by starting over: the folder the
// key it replaced went into, null when it is not kept, and, when the audit
// log could not record it, why.
public sealed record KeyReplaced(string? SetAsideIn, string? NotRecorded);
