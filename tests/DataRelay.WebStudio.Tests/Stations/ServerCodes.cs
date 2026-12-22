using System.Reflection;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Dispatch;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Programs.Reading;
using DataRelay.Engine.Validation;
using DataRelay.WebStudio.Stations;

namespace DataRelay.WebStudio.Tests.Stations;

// Every code a configuration error of the server can carry: the engine's,
// listed by what makes them, each piece's own, listed by the piece in the
// catalog the studio runs with, and the studio's.
internal static class ServerCodes
{
    public static IReadOnlyList<string> All() =>
    [
        .. Constants(typeof(FieldCodes)),
        .. Constants(typeof(StationCodes)),
        .. Constants(typeof(ProgramCodes)),
        .. Constants(typeof(SecretCodes)),
        .. EngineSetup.Catalog.Pieces.SelectMany(piece => piece.Codes),
        .. Constants(typeof(StationErrorCodes))
    ];

    private static IEnumerable<string> Constants(Type type) =>
        type.GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(field => field.IsLiteral && field.FieldType == typeof(string))
            .Select(field => (string)field.GetRawConstantValue()!);
}
