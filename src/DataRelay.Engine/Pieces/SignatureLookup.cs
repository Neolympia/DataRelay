namespace DataRelay.Engine.Pieces;

// What asking the database for a procedure's signature gave. A database that
// does not answer is never a signature, empty or different.
public abstract record SignatureLookup;

// Parameters in the order the procedure declares them, the return value left
// out. The list is compared by content, since a record would compare it by
// reference.
public sealed record SignatureFound(IReadOnlyList<ProcedureParameter> Parameters) : SignatureLookup
{
    public bool Equals(SignatureFound? other) => other is not null && Parameters.SequenceEqual(other.Parameters);

    public override int GetHashCode() => Parameters.Count;
}

// No procedure by that name that the login can see. A database may hide an
// object the login has no permission on, so this does not say whether the
// procedure exists.
public sealed record SignatureNotFound : SignatureLookup;

// The server could not be reached or refused the query; Detail is the
// database driver's message, which may name the server but never the
// credential.
public sealed record SignatureUnreachable(string Detail) : SignatureLookup;

// The server answered and turned the station's login away, or the login
// cannot open the database it names: a credential to correct, not a network
// to wait for. Detail is the driver's message, as above.
public sealed record SignatureLoginRefused(string Detail) : SignatureLookup;
