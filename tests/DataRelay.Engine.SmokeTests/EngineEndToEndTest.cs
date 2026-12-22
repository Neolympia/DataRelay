using DataRelay.Contracts;
using DataRelay.Engine.Observability;
using DataRelay.Engine.Pieces;
using Xunit;

namespace DataRelay.Engine.SmokeTests;

// The whole service, assembled as every host assembles it (EchoBench),
// running a transaction that calls a real stored procedure in a real SQL
// Server, triggered from a real OPC UA server over an encrypted session.
// Nothing is faked below this line but the protection of the data key.
[Collection(EchoBlockTurns.Name)]
public sealed class EngineEndToEndTest(S7PlcFixture plc, SqlServerFixture sql)
    : IClassFixture<S7PlcFixture>, IClassFixture<SqlServerFixture>, IDisposable
{
    private readonly EchoBench _bench = new(plc, sql);

    // A trigger raised on the PLC makes the service read the inputs, call the
    // stored procedure and write its outputs back, then answer Done and reset
    // the trigger; the dashboard's snapshot of the run must agree with what
    // the PLC was told. Without this the pieces could each pass alone and
    // still not work together.
    [Fact]
    public async Task Service_RunsAPlcTriggeredStoredProcedureAndAnswersThePlc()
    {
        plc.SkipWhenAbsent();
        sql.SkipWhenAbsent();
        CancellationToken ct = TestContext.Current.CancellationToken;
        await using EchoBench.Running service = await _bench.StartAsync(
            plc.EndpointUrl, SqlServerFixture.EchoProcedureName, new PhaseTimeoutsConfig(ReadMs: 2_000, ExecuteMs: 5_000, WriteMs: 2_000), ct);

        await using IPlcSession probe = await plc.ConnectAsync(service.Station, ct);
        await Task.Delay(1_000, ct);
        await EchoBench.RequestAsync(probe, 21, "abc", ct);

        await EchoBench.WaitForAnswerAsync(probe, TimeSpan.FromSeconds(10), ct);

        IReadOnlyList<object?> values = await probe.ReadAsync([EchoBench.Error, EchoBench.Code, EchoBench.Message, EchoBench.Doubled, EchoBench.LabelUpper], ct);

        Assert.True(values[0] is false, $"Run failed with code {values[1]}: {values[2]}");
        Assert.Equal(42, values[3]);
        Assert.Equal("ABC", values[4]);

        // The program ends by resetting the trigger, so the engine lowered it
        // itself.
        IReadOnlyList<object?> trigger = await probe.ReadAsync([EchoBench.Trigger], ct);
        Assert.Equal((short)0, trigger[0]);

        // The same run seen from the outside: this is what the dashboard
        // reads, and it has to agree with what the PLC was told.
        StationSnapshot snapshot = service.Snapshot();
        Assert.Equal(StationStatus.Connected, snapshot.Status);
        TransactionSnapshot echo = snapshot.Transactions[0];
        Assert.Equal(1, echo.Runs);
        Assert.Equal(0, echo.Failures);
        Assert.Equal(RunOutcome.Succeeded, echo.LastOutcome);
        Assert.NotNull(echo.LastDurationMs);
    }

    public void Dispose() => _bench.Dispose();
}
