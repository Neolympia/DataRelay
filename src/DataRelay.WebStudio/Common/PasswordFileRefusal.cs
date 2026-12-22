namespace DataRelay.WebStudio.Common;

// Why a file under a password was not opened. Each one leaves everything as
// it was.
public enum PasswordFileRefusal
{
    // Not a file of this kind, or one cut short.
    Damaged,

    // The password is wrong, or the content was altered. The tag is computed
    // from both, so nothing can tell the two apart.
    PasswordMismatch,
}
