using DataRelay.Engine.Secrets;

namespace DataRelay.Engine.Pieces;

// What a piece may draw from the data key: a password for one use of its
// own, never another piece's, the key itself or what else is kept under it. HKDF ties each
// password to its use, so one shown never gives away another. When no key
// opens it throws rather than answering, since nothing a piece keeps under
// such a password could be opened either.
public interface IPieceSecrets
{
    Secret PasswordFor(string use);
}
