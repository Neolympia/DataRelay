using System.Diagnostics;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Secrets;

namespace DataRelay.WebStudio.Tests.Stations;

// Stands in for the database behind a signature: answers each procedure with
// the lookup given for it, or with the one given for all, and never answers
// when the lookup is null. The real reader is tried against a real SQL
// Server in the engine's smoke tests and in the studio's API tests.
internal sealed class StandInReader : IProcedureSignatureReader
{
    private readonly Func<string, SignatureLookup?> _answer;

    public StandInReader(SignatureLookup? answer)
    {
        _answer = _ => answer;
    }

    public StandInReader(IReadOnlyDictionary<string, SignatureLookup?> answers)
    {
        _answer = procedure => answers[procedure];
    }

    public List<string> Procedures { get; } = [];

    public int Calls => Procedures.Count;

    public string? LastProcedure => Procedures.LastOrDefault();

    public string? LastConnection { get; private set; }

    public async Task<SignatureLookup> ReadAsync(Secret connectionString, string procedure, CancellationToken ct)
    {
        Procedures.Add(procedure);
        LastConnection = connectionString.Reveal();
        if (_answer(procedure) is { } answer)
        {
            return answer;
        }

        await Task.Delay(Timeout.Infinite, ct);
        throw new UnreachableException();
    }
}
