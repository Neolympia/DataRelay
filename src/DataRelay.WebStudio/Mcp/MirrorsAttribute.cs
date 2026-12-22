namespace DataRelay.WebStudio.Mcp;

// The studio's route a tool does the work of, as the route table writes it
// (for example "GET /api/state"). A test pairs every route with its tool and
// checks that both ask for the same capability, so an AI can do neither more
// nor less than a person with the same role.
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class MirrorsAttribute(string method, string route) : Attribute
{
    public string Method { get; } = method;

    public string Route { get; } = route;
}
