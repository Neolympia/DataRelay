using Microsoft.AspNetCore.Mvc;

namespace DataRelay.WebStudio.Common;

public static class SmallBody
{
    // A name, an address, or a reason of the longest there may be, several
    // times over.
    public const int MaxBytes = 16 * 1024;

    // A route whose body is no more than that: what it takes in is not left
    // to the framework's own limit of 30 MB, nor is what it writes of it in
    // the audit log.
    public static TBuilder TakesASmallBody<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder => builder.WithMetadata(new RequestSizeLimitAttribute(MaxBytes));
}
