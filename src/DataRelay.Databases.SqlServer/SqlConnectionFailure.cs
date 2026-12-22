using System.ComponentModel;
using System.Security.Authentication;
using DataRelay.Engine.Pieces;
using Microsoft.Data.SqlClient;

namespace DataRelay.Databases.SqlServer;

// Why a connection did not open, from what SqlClient says of it.
internal static class SqlConnectionFailure
{
    // The database cannot be opened by the login (4060), or not in its
    // security context (916).
    private static readonly HashSet<int> Database = [4060, 916];

    // Login failed (18456), from an untrusted domain (18452), account locked
    // out (18486), password expired (18487) or to be changed (18488).
    private static readonly HashSet<int> Login = [18456, 18452, 18486, 18487, 18488];

    // Windows' own errors for a certificate: untrusted root, another name
    // than the server's, expired, and a chain that ends in an untrusted root.
    private static readonly HashSet<int> Certificate =
        [unchecked((int)0x80090325), unchecked((int)0x80090322), unchecked((int)0x80090328), unchecked((int)0x800B0109)];

    public static ConnectionStanding StandingOf(Exception failure)
    {
        int[] numbers = failure is SqlException sql ? [.. sql.Errors.Cast<SqlError>().Select(error => error.Number)] : [];

        // The database first: SQL Server adds a failed login to the error of
        // a database it cannot open, though the login itself is good.
        return numbers.Any(Database.Contains) ? ConnectionStanding.DatabaseRefused
            : numbers.Any(Login.Contains) ? ConnectionStanding.LoginRefused
            : numbers.Any(Certificate.Contains) || Causes(failure).Any(IsCertificate) ? ConnectionStanding.CertificateRefused
            : ConnectionStanding.Unreachable;
    }

    private static bool IsCertificate(Exception cause) =>
        cause is AuthenticationException || (cause is Win32Exception windows && Certificate.Contains(windows.NativeErrorCode));

    private static IEnumerable<Exception> Causes(Exception failure)
    {
        for (Exception? cause = failure.InnerException; cause is not null; cause = cause.InnerException)
        {
            yield return cause;
        }
    }
}
