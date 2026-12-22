using System.Text.Json.Nodes;
using DataRelay.Contracts;
using DataRelay.Engine.Hosting;
using DataRelay.WebStudio.Stations;
using Xunit;

namespace DataRelay.WebStudio.Tests.Stations;

// The schema files in docs/ are what an integrator, or an AI, is handed to
// write a transaction: the schemas the studio serves, generated from the
// contracts, one naming no PLC type and one for each controller compiled in,
// with its types, in docs/pieces/.
public sealed class TransactionSchemaFileTest
{
    private const string Rewrite = "DATARELAY_WRITE_SCHEMA";

    // Each schema file in docs/ is exactly the schema the studio serves today
    // for no controller or for its controller, and every controller compiled
    // in has one. Risk: a stale file that checks integrators' transactions
    // against rules or types the engine no longer has, or a controller whose
    // integrators have no schema of its types.
    [Fact]
    public void SchemaFiles_AreTheOnesTheStudioServes()
    {
        var schemas = new TransactionSchemas(EngineSetup.Catalog);
        List<(string File, string? Controller)> files = [("transaction.schema.json", null)];
        files.AddRange(EngineSetup.Catalog.Controllers.Select(controller =>
            ($"pieces/{controller.Name.ToLowerInvariant()}.transaction.schema.json", (string?)controller.Name)));

        foreach ((string name, string? controller) in files)
        {
            string file = Path.Combine(Repository.Root(), "docs", name);
            string served = JsonNode.Parse(controller is null ? schemas.Neutral : schemas.Of(controller)!)!.ToJsonString(StationConfigJson.Options).ReplaceLineEndings("\n") + "\n";

            if (Environment.GetEnvironmentVariable(Rewrite) == "1")
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, served);
            }

            Assert.True(
                File.Exists(file) && File.ReadAllText(file).ReplaceLineEndings("\n") == served,
                $"docs/{name} is out of date with the schema the studio serves; run the tests once with {Rewrite}=1 to write it again.");
        }
    }
}
