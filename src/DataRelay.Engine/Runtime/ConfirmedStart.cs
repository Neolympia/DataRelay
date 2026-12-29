using DataRelay.Engine.Diagnostics;

namespace DataRelay.Engine.Runtime;

// What reading a start's tags again said. Holds with an Error too: a read that
// fails is answered by the run it stops. FirstRead holds what the first READ
// of the blocks asks for when it went in the same request.
internal sealed record ConfirmedStart(bool Holds, TransactionError? Error, IReadOnlyList<object?>? FirstRead, TimeSpan Took);
