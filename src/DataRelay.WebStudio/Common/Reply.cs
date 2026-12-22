namespace DataRelay.WebStudio.Common;

// What a route answers, built once for the route and for the MCP tool that
// mirrors it, so the two cannot drift: the value, or a refusal with its
// status, or the route's own body with a status that may say it failed (a
// station's errors), or a bare status when the route answers with no body (a
// station that does not exist, a change done).
public sealed class Reply
{
    private Reply(object? value, Refusal? refusal, int status)
    {
        Value = value;
        Refusal = refusal;
        Status = status;
    }

    public object? Value { get; }

    public Refusal? Refusal { get; }

    public int Status { get; }

    public static Reply Ok(object value) => new(value, null, StatusCodes.Status200OK);

    public static Reply No(Refusal refusal, int status) => new(null, refusal, status);

    // A body the route sends whatever happened, its status telling which.
    public static Reply Answer(object body, int status) => new(body, null, status);

    public static Reply NoContent { get; } = new(null, null, StatusCodes.Status204NoContent);

    // A change done, answered with 200 and no body.
    public static Reply Done { get; } = new(null, null, StatusCodes.Status200OK);

    public bool Failed => Status >= StatusCodes.Status400BadRequest;

    public static Reply NotFound { get; } = new(null, null, StatusCodes.Status404NotFound);

    // A role that does not reach, as the authorization of a route answers it.
    public static Reply Forbidden { get; } = new(null, null, StatusCodes.Status403Forbidden);

    public static Reply OkOrNotFound(object? value) => value is null ? NotFound : Ok(value);

    public IResult ToResult() => Refusal is { } refusal
        ? refusal.As(Status)
        : Value is { } value ? Results.Json(value, statusCode: Status) : Results.StatusCode(Status);
}
