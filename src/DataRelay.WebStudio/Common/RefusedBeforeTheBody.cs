namespace DataRelay.WebStudio.Common;

// What a route open to nobody signed in asks before a large body is read:
// null when the request may go on.
public sealed record RefusedBeforeTheBody(Func<HttpContext, IResult?> Why);
