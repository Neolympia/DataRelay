namespace DataRelay.WebStudio.KeyCopy;

// What the page shows about the key copy. CopyDue says a new copy is needed:
// none was made here, or the last one holds another key. Computer is this
// machine's name, one of the words a password may not hold, so the page can
// tick that rule off as the server judges it.
public sealed record KeyCopyStatus(DateTimeOffset? LastCopy, bool CopyDue, string Computer);
