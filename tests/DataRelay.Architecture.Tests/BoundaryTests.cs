using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using DataRelay.Engine.Configuration;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Secrets;
using DataRelay.WebStudio.Hosting;
using Mono.Cecil;
using NetArchTest.Rules;
using Xunit;

namespace DataRelay.Architecture.Tests;

// The boundaries AGENTS.md describes, read from the compiled assemblies so
// that crossing one fails the build rather than waiting for a reviewer.
public sealed partial class BoundaryTests
{
    private static readonly Types Engine = Types.InAssembly(typeof(Station).Assembly);

    // Each project has its place, read from its name, and references only
    // the projects below it: the contracts nothing; the engine the
    // contracts; a controller, a protocol, a database provider or a device
    // probe (DataRelay.Controllers.X, DataRelay.Protocols.X,
    // DataRelay.Databases.X, DataRelay.Probes.X) the engine and the contracts
    // alone, never another piece; a bridge (DataRelay.Protocols.X.Y,
    // DataRelay.Probes.X.Y) its protocol or probe X and its controller Y
    // besides;
    // the engine's hosting, the one place that lists the pieces, every one of
    // them; the studio the engine, its hosting and the contracts, never a
    // piece. Read from every assembly built beside these tests, so a project
    // added later is held too, and one with no place is refused until a rule
    // lets it in. Risk: a piece that knows another, so adding or removing one
    // changes the rest; the engine or the studio naming a piece.
    [Fact]
    public void EachProject_ReferencesOnlyWhatItsPlaceAllows()
    {
        Assert.Contains(Shipped, assembly => IsPiece(assembly.GetName().Name!));
        Assert.Contains(Shipped, assembly => IsBridge(assembly.GetName().Name!, out _, out _));

        List<string> crossing = [];
        foreach (Assembly assembly in Shipped)
        {
            string name = assembly.GetName().Name!;
            if (MayReference(name) is not { } allowed)
            {
                crossing.Add($"{name} has no place");
                continue;
            }

            crossing.AddRange(assembly.GetReferencedAssemblies()
                .Select(reference => reference.Name!)
                .Where(reference => reference.StartsWith("DataRelay", StringComparison.Ordinal) && !allowed.Contains(reference))
                .Select(reference => $"{name} -> {reference}"));
        }

        Assert.Empty(crossing);
    }

    // A test project DataRelay.X.Tests references the project it tests and
    // what the tests share, DataRelay.Testing, which references the engine
    // alone; so a piece reaches only the tests of that piece and of the
    // projects above it, and the engine's tests run on the test pieces
    // alone. Two stand apart: these tests read every project, and the
    // integration tests drive the real pieces through the engine's hosting.
    // Read from the project files, as a test project is no assembly the
    // program ships. Risk: a generic test that passes only with Siemens' or
    // SQL Server's rules, so a new piece is tried against an engine checked
    // on another's.
    [Fact]
    public void ATestProject_ReferencesOnlyWhatItTests()
    {
        string tests = Path.Combine(Repository.Root(), "tests");
        List<string> crossing = [];
        foreach (string project in Directory.EnumerateFiles(tests, "*.csproj", SearchOption.AllDirectories))
        {
            string name = Path.GetFileNameWithoutExtension(project);
            string[] allowed = name switch
            {
                "DataRelay.Testing" => ["DataRelay.Engine"],
                "DataRelay.Architecture.Tests" => ["DataRelay.WebStudio", "DataRelay.Testing"],
                "DataRelay.Engine.SmokeTests" => ["DataRelay.Engine.Hosting", "DataRelay.Testing"],
                _ when name.EndsWith(".Tests", StringComparison.Ordinal) => [name[..^".Tests".Length], "DataRelay.Testing"],
                _ => []
            };

            crossing.AddRange(ProjectReference().Matches(File.ReadAllText(project))
                .Select(reference => Path.GetFileNameWithoutExtension(reference.Groups[1].Value))
                .Where(reference => !allowed.Contains(reference))
                .Select(reference => $"{name} -> {reference}"));
        }

        Assert.Empty(crossing);
    }

    // The engine and the pieces run with --no-web as well, so only the studio
    // may know the web. Risk: an engine or a piece that references the web
    // stack, so that a start without the web breaks.
    [Fact]
    public void OnlyTheStudio_KnowsTheWeb()
    {
        foreach (Assembly assembly in Shipped.Where(assembly => assembly != typeof(StudioApp).Assembly))
        {
            AssertHolds(Types.InAssembly(assembly).ShouldNot().HaveDependencyOnAny("DataRelay.WebStudio", "Microsoft.AspNetCore"));
        }
    }

    // The library a piece is built on is used by that piece alone: the OPC
    // UA library, its sessions and its node ids, by OPC UA and its bridges,
    // where everywhere else a tag is the address its controller accepted;
    // SqlClient and System.Data's types (SqlDbType, its parameters) by SQL
    // Server's provider, where everywhere else a parameter's type is the
    // kind of value it holds. Risk: a library's types leaking into the core
    // or the studio, so a second protocol or provider means changing them.
    [Theory]
    [InlineData("Opc.Ua", "DataRelay.Protocols.OpcUa")]
    [InlineData("Microsoft.Data.SqlClient", "DataRelay.Databases.SqlServer")]
    [InlineData("System.Data", "DataRelay.Databases.SqlServer")]
    public void APiecesLibrary_IsUsedByThatPieceAlone(string library, string piece)
    {
        foreach (Assembly assembly in Shipped.Where(assembly => !IsWithin(assembly.GetName().Name!, piece)))
        {
            AssertHolds(Types.InAssembly(assembly).ShouldNot().HaveDependencyOn(library));
        }
    }

    // Of the secrets, what a piece is to the rest of the engine knows only a
    // secret's value and a file written whole, never the data key or how it
    // is kept; which parts of the engine it knows, the module map says. A
    // piece built against it then needs nothing of how the data key is kept,
    // and a change there never reaches it.
    [Fact]
    public void Pieces_KnowOfTheSecretsOnlyAValueAndAFileWrittenWhole()
    {
        AssertHolds(Engine.That().ResideInNamespace("DataRelay.Engine.Pieces")
            .ShouldNot().HaveDependencyOnAny(SecretsButWhatAPieceIsHanded()));
    }

    // A controller, a protocol, a bridge, a database provider or a probe
    // touches, of the engine, only the contract of the pieces and what every
    // part shares: never the station, the programs, the runtime, the data key
    // (what it may draw from it is IPieceSecrets). Which other pieces it may
    // know, its project says. Risk: a piece reaching into the core, so a
    // change there breaks every piece.
    [Fact]
    public void APiece_TouchesOnlyTheContractOfThePieces()
    {
        Assembly[] pieces = [.. Shipped.Where(assembly => IsPiece(assembly.GetName().Name!) || IsBridge(assembly.GetName().Name!, out _, out _))];
        Assert.NotEmpty(pieces);
        foreach (Assembly piece in pieces)
        {
            AssertHolds(Types.InAssembly(piece)
                .ShouldNot().HaveDependencyOnAny(BeyondWhatAPieceMayKnow()));
        }
    }

    // A program is handed its station's controller and its database's types
    // rather than knowing any: of the pieces it knows only those, the
    // controller's interface (and what every piece is, which it extends),
    // what a controller's and a database's types are in the engine's neutral
    // terms, the tags and parameters it hands the pieces, and the values it is
    // told its start condition's tags hold. The sessions,
    // the executors and the catalog run programs, and a program reaching
    // them would run itself. Which parts of the engine it knows, the module
    // map says.
    [Fact]
    public void Programs_KnowOfThePiecesOnlyWhatTheyAreHanded()
    {
        string[] known = ["IPiece", "IController", "IPlcTypes", "PlcType", "ValueForm", "IParameterTypes", "ParameterType", "ValueFamily", "PlcTag", "WatchedValue", "ProcedureParameter"];
        string[] piecesButThese = [.. Engine.That().ResideInNamespace("DataRelay.Engine.Pieces")
            .GetTypes().Where(type => !known.Contains(type.Name)).Select(type => type.FullName!)];
        Assert.NotEmpty(piecesButThese);
        AssertHolds(Engine.That().ResideInNamespace("DataRelay.Engine.Programs")
            .ShouldNot().HaveDependencyOnAny(piecesButThese));
    }

    // What reads, runs and reports every station (the station, the programs,
    // the runtime, the rules every validation shares, the diagnostics) works on
    // the neutral type a controller gives and never names one of a
    // controller's types in a text it writes: every type of every controller
    // compiled in is looked for, as a whole word, in each string of their
    // code and their resources. Risk: a message that speaks Siemens to a
    // station of another controller, or a rule written for one controller's
    // types that holds for none other.
    [Fact]
    public void TheCore_WritesNoTypeOfAController()
    {
        string[] names = [.. EngineSetup.Catalog.Controllers.SelectMany(controller => controller.Types.All).Select(type => type.Name).Distinct()];
        Assert.NotEmpty(names);
        var named = new Regex($@"\b({string.Join('|', names)})\b");

        List<string> found = [];
        foreach (string folder in (string[])["Configuration", "Programs", "Runtime", "Validation", "Diagnostics"])
        {
            string root = Path.Combine(Repository.Root(), "src", "DataRelay.Engine", folder);
            foreach (string file in Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories).Concat(Directory.EnumerateFiles(root, "*.resx", SearchOption.AllDirectories)))
            {
                Regex texts = file.EndsWith(".resx", StringComparison.Ordinal) ? ResourceValue() : StringLiteral();
                foreach (Match text in texts.Matches(File.ReadAllText(file)))
                {
                    found.AddRange(named.Matches(text.Value).Select(name => $"{Path.GetFileName(file)}: {name.Value} in {text.Value}"));
                }
            }
        }

        Assert.Empty(found);
    }

    [GeneratedRegex("\"(?:[^\"\\\\\\n]|\\\\.)*\"")]
    private static partial Regex StringLiteral();

    [GeneratedRegex("<value>[^<]*</value>")]
    private static partial Regex ResourceValue();

    // The terminal's commands reach the other modules through their routes
    // alone: of a module they use only the shapes a route reads or answers,
    // never what does its work, so a command can decide nothing its route
    // does not, as the page cannot. Read from the compiled code, every type
    // a command names, its closures' included: a shape is often declared
    // inside its module's endpoints, which a test by namespace would take
    // for the endpoints themselves.
    [Fact]
    public void Commands_KnowOtherModulesOnlyByTheShapesOfTheirRoutes()
    {
        Assembly studio = typeof(StudioApp).Assembly;
        using ModuleDefinition module = ModuleDefinition.ReadModule(studio.Location);
        string[] crossing = [.. module.GetTypes()
            .Where(type => CompiledTypes.Outermost(type).Namespace == "DataRelay.WebStudio.Commands")
            .SelectMany(CompiledTypes.NamedBy)
            .Select(reference => studio.GetType(reference.FullName.Replace('/', '+')))
            .OfType<Type>()
            .Where(type => Outermost(type).Namespace is { } name && name.StartsWith("DataRelay.WebStudio.", StringComparison.Ordinal)
                && name is not ("DataRelay.WebStudio.Common" or "DataRelay.WebStudio.Commands")
                && !IsShape(type))
            .Select(type => type.FullName!)
            .Distinct()];

        Assert.Empty(crossing);
    }

    // Only a command asks at the console: the server never reads its own
    // standard input, so it behaves started by hand as under a service
    // manager, where nobody could answer, and whatever a person types goes
    // through a route. Read from the compiled code, every call that reads the
    // console outside the commands; the start, which runs them, reaches the
    // console only through their terminal.
    [Fact]
    public void OnlyTheCommands_ReadTheConsole()
    {
        using ModuleDefinition module = ModuleDefinition.ReadModule(typeof(StudioApp).Assembly.Location);
        string[] reading = [.. module.GetTypes()
            .Where(type => CompiledTypes.Outermost(type).Namespace != "DataRelay.WebStudio.Commands")
            .SelectMany(type => type.Methods)
            .Where(method => method.HasBody && method.Body.Instructions.Any(instruction => instruction.Operand is MethodReference called && ReadsTheConsole(called)))
            .Select(method => $"{method.DeclaringType.FullName}.{method.Name}")
            .Distinct()];

        Assert.Empty(reading);
    }

    private static bool ReadsTheConsole(MethodReference called) =>
        called.DeclaringType.FullName == "System.Console"
        && called.Name is "get_In" or "Read" or "ReadLine" or "ReadKey" or "OpenStandardInput" or "SetIn";

    // Every assembly the program is built from, read from beside these tests.
    private static readonly Assembly[] Shipped = [.. Directory.EnumerateFiles(AppContext.BaseDirectory, "DataRelay*.dll")
        .Select(file => Path.GetFileNameWithoutExtension(file))
        .Where(name => !name.EndsWith(".Tests", StringComparison.Ordinal) && name != "DataRelay.Testing")
        .Select(name => Assembly.Load(name))];

    // The projects a project may reference, or null when its name gives it
    // no place.
    private static string[]? MayReference(string project) => project switch
    {
        "DataRelay.Contracts" => [],
        "DataRelay.Engine" => ["DataRelay.Contracts"],
        "DataRelay.Engine.Hosting" => [.. Shipped.Select(assembly => assembly.GetName().Name!).Where(name => name is not ("DataRelay" or "DataRelay.Engine.Hosting"))],
        "DataRelay" => ["DataRelay.Contracts", "DataRelay.Engine", "DataRelay.Engine.Hosting"],
        _ when IsBridge(project, out string end, out string controller) => ["DataRelay.Contracts", "DataRelay.Engine", end, controller],
        _ when IsPiece(project) => ["DataRelay.Contracts", "DataRelay.Engine"],
        _ => null
    };

    private static bool IsPiece(string project) => PieceName().IsMatch(project);

    // A bridge of protocol X to controller Y is DataRelay.Protocols.X.Y, one
    // of probe X to controller Y DataRelay.Probes.X.Y; its end is that
    // protocol or probe.
    private static bool IsBridge(string project, out string end, out string controller)
    {
        Match bridge = BridgeName().Match(project);
        end = bridge.Success ? $"DataRelay.{bridge.Groups[1].Value}.{bridge.Groups[2].Value}" : "";
        controller = bridge.Success ? $"DataRelay.Controllers.{bridge.Groups[3].Value}" : "";
        return bridge.Success;
    }

    private static bool IsWithin(string project, string piece) =>
        project == piece || project.StartsWith(piece + ".", StringComparison.Ordinal);

    [GeneratedRegex(@"\ADataRelay\.(?:Controllers|Protocols|Databases|Probes)\.\w+\z")]
    private static partial Regex PieceName();

    [GeneratedRegex(@"<ProjectReference\s+Include=""([^""]+)""")]
    private static partial Regex ProjectReference();

    [GeneratedRegex(@"\ADataRelay\.(Protocols|Probes)\.(\w+)\.(\w+)\z")]
    private static partial Regex BridgeName();

    // Every part of the engine, named as its folder is, but the ones given: a
    // part added later is forbidden too until a rule lets it in.
    private static string[] EngineBut(params string[] allowed) =>
        [.. typeof(Station).Assembly.GetTypes()
            .Select(type => type.Namespace)
            .OfType<string>()
            .Where(name => name.StartsWith("DataRelay.Engine.", StringComparison.Ordinal))
            .Select(name => string.Join('.', name.Split('.').Take(3)))
            .Distinct()
            .Where(part => !allowed.Contains(part["DataRelay.Engine.".Length..]))];

    // What of the engine neither the contract of the pieces nor a piece may
    // know: every part but the pieces' own and what every part shares.
    private static string[] BeyondWhatAPieceMayKnow() =>
        [.. EngineBut("Pieces", "Validation", "Diagnostics", "Secrets"), .. SecretsButWhatAPieceIsHanded()];

    // Every type of Secrets but Secret, the value a piece is handed, and
    // ReplacedFile, a file written whole, which is about the disk, not the
    // data key.
    private static string[] SecretsButWhatAPieceIsHanded()
    {
        string[] others = [.. typeof(Station).Assembly.GetTypes()
            .Where(type => type.Namespace == "DataRelay.Engine.Secrets" && type != typeof(Secret) && type.Name != "ReplacedFile" && !type.IsNested)
            .Select(type => type.FullName!)];
        Assert.NotEmpty(others);
        return others;
    }

    private static Type Outermost(Type type) => type.DeclaringType is { } outer ? Outermost(outer) : type;

    // A type that only carries values: an enum a route reads, such as an
    // account's role, or properties and what a record's compiler writes for
    // it, but no work of its own.
    private static bool IsShape(Type type) =>
        type.IsEnum
        || (!type.IsAbstract && !type.IsInterface
        && type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .All(method => method.IsSpecialName || method.IsDefined(typeof(CompilerGeneratedAttribute)) || method.Name is "ToString" or "Equals" or "GetHashCode" or "PrintMembers" or "Deconstruct")
        && type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .All(field => field.IsDefined(typeof(CompilerGeneratedAttribute))));

    private static void AssertHolds(ConditionList rule)
    {
        NetArchTest.Rules.TestResult result = rule.GetResult();
        Assert.True(result.IsSuccessful, "Crossing the boundary: " + string.Join(", ", result.FailingTypeNames ?? []));
    }
}
