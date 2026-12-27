namespace DataRelay.WebStudio.Common;

public static class RouteName
{
    // A name as it was before it became a segment of an address: a slash
    // inside one stays written as %2F.
    public static string InPath(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        return name.Replace("%2F", "/", StringComparison.OrdinalIgnoreCase);
    }
}
