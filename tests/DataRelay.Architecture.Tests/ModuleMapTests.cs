using System.Reflection;
using DataRelay.Engine.Configuration;
using DataRelay.WebStudio.Hosting;
using Mono.Cecil;
using Xunit;

namespace DataRelay.Architecture.Tests;

// The parts of the engine and the modules of the studio, each with the parts
// it may know and the reason. A dependency the map does not hold is a design
// change: it is written here, with its reason, before the code may take it.
public sealed class ModuleMapTests
{
    private static readonly Dictionary<string, string[]> EngineMap = new()
    {
        // The rules every validation shares sit below everything else, so the
        // station and its transactions use them without using each other.
        ["Validation"] = [],

        // The error codes are a contract with the PLC, shared by every part
        // that can fail, so they sit below whatever runs.
        ["Diagnostics"] = [],

        // What is kept encrypted says whether a value is kept and opens, never
        // what a missing one means to a station or how the page words it.
        ["Secrets"] = [],

        // The aliases are drawn from the data key and seal their dictionary
        // with it; what names the plant is handed to them, so a change to how
        // a station is read never reaches whatever logs.
        ["Logs"] = ["Secrets"],

        // What a piece is to the engine: the rules, the error codes and a
        // secret's value, so a piece needs nothing else of the engine.
        ["Pieces"] = ["Validation", "Diagnostics", "Secrets"],

        // A program is handed its controller and its database's types and
        // knows neither its station nor what runs it.
        ["Programs"] = ["Validation", "Diagnostics", "Pieces"],

        // A program is read once and run many times: reading and running work
        // on the program and never on each other, so a rule of the file is
        // never checked at each run.
        ["Programs.Reading"] = ["Programs", "Validation", "Diagnostics", "Pieces"],
        ["Programs.Running"] = ["Programs", "Validation", "Diagnostics", "Pieces"],

        // What picks a station's piece at work, with the connection its
        // credential holds.
        ["Dispatch"] = ["Validation", "Secrets", "Pieces"],

        // The search knows the pieces and the protocols at work and nothing
        // of a station, so it cannot disturb what runs.
        ["Search"] = ["Dispatch", "Pieces"],

        // A station is read with its pieces and its programs as read, never
        // run: reading a file needs no running engine.
        ["Configuration"] = ["Validation", "Secrets", "Pieces", "Programs", "Programs.Reading"],

        // What the dashboard shows is read from the stations and their
        // programs, never from the runtime, which reports to it; why a
        // station is not connected is cut as any text from outside.
        ["Observability"] = ["Configuration", "Diagnostics", "Pieces", "Programs"],

        // The runtime runs stations already read and never reads one.
        ["Runtime"] = ["Configuration", "Diagnostics", "Dispatch", "Observability", "Pieces", "Programs", "Programs.Running"],
    };

    private static readonly Dictionary<string, string[]> StudioMap = new()
    {
        // What every module shares: capabilities, claims, refusals, private
        // files.
        ["Common"] = [],

        // Every change is recorded in the log, so it sits below every module
        // that changes something; it reaches neither access nor its copy.
        ["Audit"] = ["Common"],

        // Accounts sit below whatever builds on them; what an administrator's
        // account carries with the key passwords is declared here and kept by
        // Unlock, so the two never depend on each other both ways.
        ["Access"] = ["Audit", "Common"],

        // The log's copy follows the log, which is complete without it.
        ["AuditCopy"] = ["Audit", "Common"],

        // Log lines read back record in the log the aliases they told.
        ["Aliases"] = ["Audit", "Common"],

        // Trusting or discarding a certificate is recorded in the log.
        ["Certificates"] = ["Audit", "Common"],

        // The credentials know the stations only by the names they are given
        // (INamedCredentials), so a credential is kept without anything of
        // how a station is read or edited.
        ["Credentials"] = ["Audit", "Common"],

        // A key copy is written and put back with a record in the log, and
        // written only by who types their account's password again.
        ["KeyCopy"] = ["Access", "Audit", "Common"],

        // The live channel only carries the state: it changes nothing.
        ["Live"] = ["Common"],

        // Starting over sets the key aside and can put a key copy back.
        ["StartOver"] = ["Audit", "Common", "KeyCopy"],

        // A station names a credential, and its changes are recorded.
        ["Stations"] = ["Audit", "Common", "Credentials"],

        // Whether a station's change takes two people is the stations' to
        // keep; how many people there are for it is the accounts'.
        ["FourEyes"] = ["Access", "Audit", "Common", "Stations"],

        // A device found is told by the station made for it.
        ["Search"] = ["Audit", "Common", "Stations"],

        // A snapshot takes the accounts, the key copy's rules, where the log
        // is copied to, and who saved and approved each station.
        ["Snapshot"] = ["Access", "Audit", "AuditCopy", "Common", "KeyCopy", "Stations"],

        // The key passwords are the administrators', and a locked key can
        // still be put back from a key copy or started over.
        ["Unlock"] = ["Access", "Audit", "Common", "KeyCopy", "StartOver"],

        // The first start makes the first account or restores a snapshot with
        // its key copy.
        ["FirstStart"] = ["Access", "Audit", "Common", "KeyCopy", "Snapshot", "StartOver"],

        // A command is a client of the routes: of the modules it knows only
        // the shapes they read and answer, which BoundaryTests holds type by
        // type.
        ["Commands"] = ["Access", "Aliases", "Audit", "AuditCopy", "Common", "Credentials", "FirstStart", "KeyCopy", "Search", "Snapshot", "StartOver", "Stations", "Unlock"],

        // Each tool does the work of one route, calling what the modules
        // offer; none of them knows it.
        ["Mcp"] = ["Access", "Aliases", "Audit", "AuditCopy", "Certificates", "Common", "Credentials", "FourEyes", "KeyCopy", "Search", "Snapshot", "Stations", "Unlock"],

        // The start registers and maps every module, and nothing else knows
        // it.
        ["Hosting"] = ["Access", "Aliases", "Audit", "AuditCopy", "Certificates", "Commands", "Common", "Credentials", "FirstStart", "FourEyes", "KeyCopy", "Live", "Mcp", "Search", "Snapshot", "StartOver", "Stations", "Unlock"],
    };

    // Each part of the engine and each module of the studio names, in its
    // compiled code, only types of the parts its line in the map allows; a
    // part the map does not list is refused until a line, with its reason,
    // lets it in. Read with every type a compiled type names, its closures'
    // and nested types' included. Risk: a dependency taken by accident, which
    // makes two modules change together and is found only when splitting
    // them is already costly.
    [Theory]
    [InlineData("engine")]
    [InlineData("studio")]
    public void EachPart_DependsOnlyOnWhatTheMapAllows(string assembly)
    {
        (Assembly compiled, string root, Dictionary<string, string[]> map) = Of(assembly);
        using ModuleDefinition module = ModuleDefinition.ReadModule(compiled.Location);

        List<string> crossing = [];
        foreach (TypeDefinition type in module.GetTypes())
        {
            if (PartOf(CompiledTypes.Outermost(type).Namespace, root, map) is not { } part)
            {
                continue;
            }

            if (part.Length == 0)
            {
                crossing.Add($"{type.FullName} is in no part of the map");
                continue;
            }

            crossing.AddRange(CompiledTypes.NamedBy(type)
                .Select(named => (Named: named, Part: PartOf(CompiledTypes.NamespaceOf(named), root, map)))
                .Where(each => each.Part is { Length: > 0 } other && other != part && !map[part].Contains(other))
                .Select(each => $"{part} -> {each.Part} ({type.FullName} names {each.Named.FullName})"));
        }

        Assert.Empty(crossing.Distinct());
    }

    // The map has no cycle: following what each part may know never leads
    // back to it, so every part can be understood, tested and changed from
    // the parts below it. Risk: two parts that each need the other, which
    // can then never be told apart again.
    [Theory]
    [InlineData("engine")]
    [InlineData("studio")]
    public void TheMap_HasNoCycle(string assembly)
    {
        Dictionary<string, string[]> map = Of(assembly).Map;
        Assert.All(map.Values.SelectMany(known => known), known => Assert.True(map.ContainsKey(known), $"{known} is not in the map"));

        List<string> cycles = [];
        foreach (string part in map.Keys)
        {
            if (PathBack(part, part, map, []) is { } path)
            {
                cycles.Add(string.Join(" -> ", [part, .. path]));
            }
        }

        Assert.Empty(cycles);
    }

    private static (Assembly Compiled, string Root, Dictionary<string, string[]> Map) Of(string assembly) => assembly switch
    {
        "engine" => (typeof(Station).Assembly, "DataRelay.Engine", EngineMap),
        "studio" => (typeof(StudioApp).Assembly, "DataRelay.WebStudio", StudioMap),
        _ => throw new ArgumentOutOfRangeException(nameof(assembly), assembly, "No such map.")
    };

    // The part of the map a namespace belongs to, the longest that holds it;
    // "" for a namespace under the root that no part holds, and null for one
    // outside the root (the program's own start, the framework, what the
    // compiler generates).
    private static string? PartOf(string space, string root, Dictionary<string, string[]> map)
    {
        if (!space.StartsWith(root + ".", StringComparison.Ordinal))
        {
            return null;
        }

        string inside = space[(root.Length + 1)..];
        return map.Keys
            .Where(part => inside == part || inside.StartsWith(part + ".", StringComparison.Ordinal))
            .MaxBy(part => part.Length) ?? "";
    }

    // The parts from one of the given part's known parts back to it, or null
    // when none leads back.
    private static List<string>? PathBack(string from, string target, Dictionary<string, string[]> map, HashSet<string> seen)
    {
        foreach (string next in map[from])
        {
            if (next == target)
            {
                return [next];
            }

            if (seen.Add(next) && PathBack(next, target, map, seen) is { } rest)
            {
                return [next, .. rest];
            }
        }

        return null;
    }
}
