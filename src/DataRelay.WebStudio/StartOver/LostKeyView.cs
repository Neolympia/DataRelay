namespace DataRelay.WebStudio.StartOver;

// Lost is false once the key opens again or nothing is kept under it any more:
// then a restart is all that is left. OutOfReach says the key is there but
// this account cannot read it, which access or a drive put right.
// KeeperUnreachable says why what protects the key cannot be read, which is
// put right where DataRelay is installed, and leaves nothing else to offer.
public sealed record LostKeyView(bool Lost, bool OutOfReach, string? KeeperUnreachable, string KeyFile, string Account, string CodeFile, string SetAsideIn, int KeptForDays);
