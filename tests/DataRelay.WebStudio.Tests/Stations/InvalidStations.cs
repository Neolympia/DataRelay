using DataRelay.Contracts;
using DataRelay.Engine.Hosting;
using DataRelay.Engine.Programs.Reading;

namespace DataRelay.WebStudio.Tests.Stations;

// Station files that are wrong in every way the engine's checks know, as
// documents a person could have written, so that each check is reached the
// way production reaches it. Those on the test pieces are built as the
// contracts' objects instead.
internal static class InvalidStations
{
    private const string Start = """
        "start":{"compare":{"tag":{"address":"\"T\"","type":"Int"},"is":"Equal","value":"1"}}
        """;

    private const string Link = """
        "name":"S","controller":"Siemens","plc":{ "opcUa": { "endpointUrl": "opc.tcp://h:4840", "securityPolicy": "Basic256Sha256" } },"database":{ "credential": "Db", "sqlServer": {} }
        """;

    private const string Head = Link + """
        ,"timeouts":{"readMs":500,"executeMs":5000,"writeMs":500}
        """;

    private const string Packet = """
        {"read":{"name":"pk","tags":[{"as":"n","address":"\"N\"","type":"Int"},{"as":"txt","address":"\"X\"","type":"String","maxLength":10}]}}
        """;

    // A station that is right but for the transactions it holds.
    public static string Holding(string transactions) => "{" + Head + ",\"transactions\":[" + transactions + "]}";

    public static IReadOnlyList<string> Documents()
    {
        string[] conditions = [.. Conditions().Select((start, i) => "{\"name\":\"c" + i + "\"," + start + "}")];

        return
        [
            "{",
            "null",
            "{}",
            """{"plc":{"modbus":{}},"database":{"mongo":{}}}""",
            """{"database":{"credential":"bad name!"}}""",
            """{"plc":{"a":{},"b":{}},"database":{"a":{},"b":{}}}""",
            .. Sections(),
            "{" + Link + ""","timeouts":{"readMs":0,"executeMs":5000,"writeMs":500},"maxConcurrentExecutions":0,"transactions":[]}""",
            "{" + Head + ",\"maxConcurrentExecutions\":" + (EngineSetup.Catalog.Protocols.Max(protocol => protocol.MostWatchedTags) + 1) + "}",
            "{" + Link + ""","timeouts":{"readMs":1,"executeMs":1,"writeMs":1},"transactions":[{"name":"t"}]}""",
            Holding("null,{\"name\":\"A\"},{\"name\":\"a\"}"),
            Holding(string.Join(",", [.. conditions, .. Programs()]))
        ];
    }

    // Each piece's own invalid sections, from every piece of the catalog the
    // studio runs with.
    private static IEnumerable<string> Sections() =>
    [
        .. EngineSetup.Catalog.Protocols.SelectMany(protocol =>
            InvalidSections.Of(protocol.Name).Select(section => "{\"plc\":{\"" + protocol.Name + "\":" + section + "}}")),
        .. EngineSetup.Catalog.Providers.SelectMany(provider =>
            InvalidSections.Of(provider.Name).Select(section => "{\"database\":{\"" + provider.Name + "\":" + section + "}}"))
    ];

    // On the test pieces: a controller not in the catalog, two names no
    // address can hold, and the transactions of a station that watch one tag
    // more than its protocol watches.
    public static IReadOnlyList<StationConfig> Objects()
    {
        TransactionConfig valid = TestStation.Config().Transactions![0]!;

        return
        [
            TestStation.Config() with { Controller = "Boh" },
            TestStation.Config(".."),
            TestStation.Config(new string('n', 129)),
            TestStation.Config() with { Transactions = [.. Enumerable.Range(0, TestProtocol.MostWatched + 1).Select(i => valid with { Name = $"t{i}" })] }
        ];
    }

    // A station of the test pieces whose execute block names each kind of
    // parameter the signature check can find wrong, to be checked against a
    // database.
    public static string Calling() => """
        {"name":"S","controller":"Test","plc":{"test":{"host":"h"}},"database":{"credential":"Db","test":{}},
         "timeouts":{"readMs":500,"executeMs":5000,"writeMs":500},
         "transactions":[{"name":"calls",
         "start":{"compare":{"tag":{"address":"Plc/T","type":"Small"},"is":"Equal","value":"1"}},
         "steps":[{"execute":{"procedureName":"dbo.Echo","inputs":[
           {"parameter":"In","type":"whole","value":"1"},{"parameter":"Gone","type":"whole","value":"1"},
           {"parameter":"WantsOut","type":"whole","value":"1"},{"parameter":"Wide","type":"real","value":"1"},
           {"parameter":"Guid","type":"whole","value":"1"}],
          "outputs":[{"parameter":"Out","type":"whole","to":"o"}]}},
          {"write":{"tags":[{"address":"Plc/W","type":"Small","from":"o"}]}}]}]}
        """;

    private static IEnumerable<string> Conditions()
    {
        const string Bool = "{\"address\":\"\\\"B\\\"\",\"type\":\"Bool\"}";
        const string Int = "{\"address\":\"\\\"I\\\"\",\"type\":\"Int\"}";
        string deep = string.Concat(Enumerable.Repeat("{\"not\":", ProgramParser.MaxConditionDepth + 1))
            + "{\"event\":{\"tag\":" + Bool + ",\"is\":\"Changed\"}}"
            + new string('}', ProgramParser.MaxConditionDepth + 1);
        string wide = string.Join(",", Enumerable.Repeat("{\"compare\":{\"tag\":" + Int + ",\"is\":\"Equal\",\"value\":\"1\"}}", ProgramParser.MaxConditionBlocks + 1));

        yield return "\"start\":{}";
        yield return "\"start\":{\"all\":[]}";
        yield return "\"start\":{\"all\":[null]}";
        yield return "\"start\":{\"not\":{\"event\":{\"tag\":" + Bool + ",\"is\":\"RisingEdge\"}}}";
        yield return "\"start\":{\"compare\":{\"tag\":" + Bool + ",\"is\":\"Greater\",\"value\":\"1\"}}";
        yield return "\"start\":{\"compare\":{\"tag\":" + Int + ",\"is\":\"Equal\"}}";
        yield return "\"start\":{\"compare\":{\"is\":\"Equal\",\"value\":\"1\"}}";
        yield return "\"start\":{\"compare\":{\"tag\":" + Int + ",\"value\":\"1\"}}";
        yield return "\"start\":{\"event\":{\"tag\":" + Bool + "}}";
        yield return "\"start\":{\"event\":{\"tag\":" + Int + ",\"is\":\"RisingEdge\"}}";
        yield return "\"start\":{\"compare\":{\"tag\":" + Int + ",\"is\":\"Equal\",\"value\":\"abc\"}}";
        yield return "\"start\":{\"compare\":{\"tag\":{\"address\":\"\\\"D\\\"\",\"type\":\"Date\"},\"is\":\"Equal\",\"value\":\"x\"}}";
        yield return "\"start\":" + deep;
        yield return "\"start\":{\"all\":[" + wide + "]}";
    }

    private static string Program(string name, string rest) => "{\"name\":\"" + name + "\"," + Start + "," + rest + "}";

    private static IEnumerable<string> Programs()
    {
        string manyTags = string.Join(",", Enumerable.Repeat("{}", ProgramParser.MaxTags + 1));
        string manyVariables = string.Join(",", Enumerable.Repeat("{\"name\":\"v\",\"type\":\"Int\"}", ProgramParser.MaxVariables + 1));
        string manySteps = string.Join(",", Enumerable.Repeat("{}", ProgramParser.MaxSteps + 1));

        yield return "{\"name\":\"nostart\"}";
        yield return Program("variables", """
            "variables":[null,{"name":"v","type":"Int"},{"name":"V","type":"Int"},{"name":"","type":"Int"},{"name":"w","type":"String"},
              {"name":"x","type":"Int","maxLength":5},{"name":"y","type":"String","maxLength":300},{"name":"z","type":"Int","initial":"abc"},
              {"name":"d","type":"Date"},{"name":"e","type":"Date","initial":"x"},{"name":"u","type":"Nonsense"},{"name":"c","type":"dint"}]
            """);
        yield return Program("manyvariables", "\"variables\":[" + manyVariables + "]");
        yield return Program("manysteps", "\"steps\":[" + manySteps + "]");
        yield return Program("overclock", "\"overclock\":7");
        yield return Program("manytags", "\"steps\":[{\"read\":{\"tags\":[" + manyTags + "]}}]");
        yield return Program("blocks", """
            "steps":[null,{},{"read":{"tags":[{"as":"a","address":"\"A\"","type":"Int"}]},"set":{"variable":"a","value":"1"}}]
            """);
        yield return Program("reads", """
            "steps":[{"read":{"timeoutMs":0}},{"read":{"tags":[null,{"as":"","address":"","type":"Int"},{"as":"n1","address":"%%%","type":"Int"},
              {"as":"n2","address":"s=abc","type":"Int"},{"as":"s1","address":"\"S\"","type":"String"},
              {"as":"dup","address":"\"A\"","type":"Int"},{"as":"dup","address":"\"B\"","type":"Int"}]}}]
            """);
        yield return Program("arrays", """
            "variables":[{"name":"v","type":"Int"}],
            "steps":[{"read":{"tags":[{"as":"a0","address":"\"A0\"","type":"Int","elements":0},{"as":"a1","address":"\"A1\"","type":"Int","elements":70000},
              {"as":"a2","address":"\"A2\"","type":"Int","start":3},{"as":"a3","address":"\"A3\"","type":"Int","elements":4,"start":-1},
              {"as":"ok","address":"\"A4\"","type":"Int","elements":4},{"as":"v","address":"\"A5\"","type":"Int","elements":2}]}},
              {"set":{"variable":"v","from":"ok"}},
              {"write":{"tags":[{"address":"\"W1\"","type":"Int","from":"v","elements":4},{"address":"\"W2\"","type":"Int","value":"1","elements":4}]}}]
            """);
        yield return Program("packets", """
            "steps":[{"read":{"name":"p","tags":[{"as":"q1","address":"\"Q1\"","type":"Int"}]}},
              {"read":{"name":"P","tags":[{"as":"q2","address":"\"Q2\"","type":"Int"}]}}]
            """);
        yield return Program("sets", """
            "variables":[{"name":"v","type":"Int"}],
            "steps":[{"read":{"tags":[{"as":"n","address":"\"N\"","type":"Int"},{"as":"txt","address":"\"X\"","type":"String","maxLength":10}]}},
              {"set":{"variable":""}},{"set":{"variable":"nope","value":"1"}},{"set":{"variable":"n","value":"1"}},{"set":{"variable":"v","from":"ghost"}},
              {"set":{"variable":"v"}},{"set":{"variable":"v","value":"abc"}},{"set":{"variable":"v","from":"txt"}}]
            """);
        yield return Program("executes", "\"variables\":[{\"name\":\"iv\",\"type\":\"Int\"}],\"steps\":[" + Packet + "," + """
            {"execute":{"procedureName":"","timeoutMs":0,"inputs":[null,{"parameter":"","type":"int","value":"1"},{"parameter":"a","type":"foo","value":"1"},
              {"parameter":"b","type":"int","from":"ghost"},{"parameter":"c","type":"int"},{"parameter":"d","type":"int","from":"txt"},
              {"parameter":"e","type":"int","value":"abc"},{"parameter":"f","type":"nvarchar(10)","from":"n","fromPacket":"pk"},
              {"parameter":"g","type":"int","fromPacket":"pk"},{"parameter":"h","type":"nvarchar(max)","fromPacket":"nope"},
              {"parameter":"i","type":"nvarchar(10)","fromPacket":"pk"},{"parameter":"A","type":"int","value":"1"},{"parameter":"j","type":"tinyint","from":"n"}],
             "outputs":[null,{"parameter":"o1","type":"int","to":"x","toPacket":"y"},{"parameter":"o2","type":"int","toPacket":"y"},
              {"parameter":"o3","type":"nvarchar(max)","toPacket":"pk"},{"parameter":"o4","type":"int"},{"parameter":"o5","type":"int","to":"n"},
              {"parameter":"o6","type":"nvarchar(20)","to":"iv"}]}}]
            """);
        yield return Program("writes", "\"steps\":[" + Packet + "," + """
            {"write":{}},
            {"write":{"timeoutMs":-5,"tags":[null,{"address":"\"W1\"","type":"Int","from":"ghost"},{"address":"\"W2\"","type":"Int","value":"abc"},
              {"address":"\"W3\"","type":"Int","from":"txt"},{"address":"\"W4\"","type":"Int"}]}},
            {"write":{"fromPacket":"nope","tags":[{"address":"\"W5\"","type":"Int","from":"n"}]}},
            {"write":{"fromPacket":"pk","tags":[{"address":"\"W6\"","type":"Int","value":"1"},{"address":"\"W7\"","type":"Int","from":"nokey"},
              {"address":"\"W8\"","type":"Int","from":"txt"}]}}]
            """);
        yield return Program("end", """
            "end":{"done":{"address":"\"E1\"","type":"Bool"},"error":{"address":"\"E1\"","type":"Bool"},
              "errorCode":{"address":"\"E2\"","type":"Int"},"errorMessage":{"address":"\"E3\"","type":"Int"},
              "reset":[null,{"address":"\"R1\"","type":"Int"},{"address":"\"R2\"","type":"Int","value":"abc"}]}
            """);
        yield return Program("endflag", "\"end\":{\"done\":{\"address\":\"\\\"F1\\\"\",\"type\":\"Int\"}}");
        yield return Program("endempty", "\"end\":{}");
        yield return Program("slow", """
            "steps":[{"read":{"timeoutMs":40000,"tags":[{"as":"a","address":"\"A\"","type":"Int"}]}},
              {"write":{"timeoutMs":40000,"tags":[{"address":"\"W\"","type":"Int","from":"a"}]}}]
            """);
        yield return Program("unused", "\"steps\":[{\"read\":{\"tags\":[{\"as\":\"a\",\"address\":\"\\\"A\\\"\",\"type\":\"Int\"}]}}]");
    }
}
