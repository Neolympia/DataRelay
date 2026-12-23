using DataRelay.WebStudio.Access;
using DataRelay.WebStudio.Audit;
using DataRelay.WebStudio.Common;
using DataRelay.WebStudio.Stations;

namespace DataRelay.WebStudio.FourEyes;

// Four eyes for the whole installation: read by whoever sees the stations,
// turned on and off by an owner alone. The rule itself is DraftApprovals'.
public static class FourEyesEndpoints
{
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);

        app.MapGet("/api/four-eyes", (FourEyesSwitch fourEyes, UserStore users) => FourEyesView.Of(fourEyes, users))
            .Requires(Capability.ViewConfiguration);

        app.MapPost("/api/four-eyes/on", (HttpContext context, StationEditor editor, FourEyesSwitch fourEyes, UserStore users, CancellationToken ct) =>
            SetAsync(true, context, editor, fourEyes, users, ct)).Requires(Capability.ManageFourEyes);

        app.MapPost("/api/four-eyes/off", (HttpContext context, StationEditor editor, FourEyesSwitch fourEyes, UserStore users, CancellationToken ct) =>
            SetAsync(false, context, editor, fourEyes, users, ct)).Requires(Capability.ManageFourEyes);
    }

    private static async Task<FourEyesView> SetAsync(bool on, HttpContext context, StationEditor editor, FourEyesSwitch fourEyes, UserStore users, CancellationToken ct)
    {
        await editor.SetFourEyesAsync(on, AuditActor.Of(context), ct);
        return FourEyesView.Of(fourEyes, users);
    }
}
