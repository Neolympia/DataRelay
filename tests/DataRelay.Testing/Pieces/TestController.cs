using System.Text;
using System.Text.RegularExpressions;
using DataRelay.Engine.Pieces;

namespace DataRelay.Testing;

// A controller for the tests that are not about one kind of PLC, unlike
// Siemens in every answer: a tag is an area and a name apart by a slash, a
// type is one of TestTypes. A test that passes with it shows the engine
// asked the controller it was handed and nothing else.
public sealed partial class TestController(string name = "Test") : IController
{
    public static readonly TestController Instance = new();

    public string Name => name;

    // It has no text on the page, so its label is its title.
    public string Label => Title;

    public string Title => $"{name} controller";

    public IReadOnlyList<string> Codes => [TestTypes.TypeUnknown];

    public string AddressForm => "Area/Tag";

    public string? Canonical(string text) => Written().IsMatch(text) ? text : null;

    public IPlcTypes Types => TestTypes.Instance;

    // A script of its own, when a test gives it one.
    public string? Page { get; init; }

    public Stream? OpenPage() => Page is null ? null : new MemoryStream(Encoding.UTF8.GetBytes(Page));

    // A tag as the tests write it.
    public static string Address(string area, string tag) => $"{area}/{tag}";

    [GeneratedRegex(@"^\w+(/\w+)+$")]
    private static partial Regex Written();
}
