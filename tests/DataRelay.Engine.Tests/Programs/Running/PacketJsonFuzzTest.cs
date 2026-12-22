using CsCheck;
using DataRelay.Engine.Diagnostics;
using DataRelay.Engine.Pieces;
using DataRelay.Engine.Programs;
using DataRelay.Engine.Programs.Running;
using Xunit;

namespace DataRelay.Engine.Tests.Programs.Running;

// A packet comes back from a stored procedure someone else wrote, and goes out
// with whatever values the PLC holds: either way its content can be anything.
[Collection(PropertyTests.Name)]
public sealed class PacketJsonFuzzTest
{
    // A packet of every type, written as DataRelay writes one: the seed the
    // procedures' answers are edited from.
    private static readonly (string Key, DatumShape Shape)[] Written =
    [
        .. PacketJsonTests.Values.Select((row, at) => ($"X{at}", new DatumShape(row.Data.Item1, row.Data.Item3, row.Data.Item4))),
    ];

    private static string Seed() =>
        PacketJson.Write([.. PacketJsonTests.Values.Select((row, at) => new PacketValue($"X{at}", row.Data.Item1, row.Data.Item2))]);

    // Whatever text a procedure hands back, edited from a real packet, reading
    // it and taking each of its values for a tag of any type, alone or as an
    // array, gives the value or a TransactionException with the reason, and
    // nothing else. Any other exception would stop the run without telling
    // the PLC, or whoever wrote the procedure, what in the packet was wrong.
    [Fact]
    public void AnyReturnedPacket_GivesItsValuesOrAReason()
    {
        IReadOnlyList<PlcType> types = TestTypes.Instance.All;

        Gen.Select(JsonFuzz.Edited([Seed()]), Gen.Int[0, types.Count - 1], Gen.Int[0, 2]).Sample((text, type, form) =>
        {
            var other = new DatumShape(types[type], form == 1 ? 3 : null, form == 2 ? 2 : null);
            Exception? error = Record.Exception(() =>
            {
                ReturnedPacket packet = PacketJson.ReadObject(text, "@Esito");
                foreach ((string key, DatumShape shape) in Written)
                {
                    Assert.True(Record.Exception(() => PacketJson.Take(packet, key, shape)) is null or TransactionException);
                    Assert.True(Record.Exception(() => PacketJson.Take(packet, key, other)) is null or TransactionException);
                }
            });

            Assert.True(error is null or TransactionException, error?.ToString());
        }, iter: 3000);
    }

    // Whatever value a tag or a procedure gave, of any CLR type and at any
    // edge, once PlcConvert has made it a datum of any PLC type, alone or an
    // array, it goes into a packet: every value a datum holds has a JSON
    // form. A value a datum may hold that the packet refused would stop
    // every run where it occurs, the procedure never called.
    [Fact]
    public void EveryValueADatumHolds_GoesIntoAPacket()
    {
        IReadOnlyList<PlcType> types = TestTypes.Instance.All;

        Gen.Select(ValueFuzz.Any(), Gen.Int[0, types.Count - 1], Gen.Bool).Sample((value, type, array) =>
        {
            var shape = new DatumShape(types[type], null, array ? 2 : null);
            object? held = null;
            if (Record.Exception(() => held = PlcConvert.ToPlc(value, shape, "x", intoTag: false)) is null)
            {
                PacketJson.Write([new PacketValue("X", shape.Type, held)]);
            }
        }, iter: 20_000);
    }
}
