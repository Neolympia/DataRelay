namespace DataRelay.Databases.SqlServer.Tests;

// "sqlServer" sections wrong in every way the provider checks, as a person
// could write them: the section has no field, so a credential written inside
// it is refused like any other field.
public static class SqlServerInvalidSections
{
    public static IReadOnlyList<string> All { get; } =
    [
        """{"connection":"Db"}""",
        """{"server":"sql01"}""",
        """[]"""
    ];
}
