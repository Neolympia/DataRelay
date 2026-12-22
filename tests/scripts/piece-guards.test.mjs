import assert from "node:assert/strict";
import { test } from "node:test";
import { isScanned, namedPieces, piecesWithoutWords, problemsOf } from "../../scripts/piece-guards.mjs";

/**
 * The pieces a line names, as piece:word.
 * @param {string} line
 */
const named = (line) => namedPieces(line).map(({ piece, word }) => `${piece}:${word}`);

// Rule: a line of generic code or text that names a piece by its name or by
// a word only that piece says is found, whatever the case, alone or as a
// part of an identifier, with the piece and the earliest such word: the controller's name, its PLC, its tool and simulator; the
// protocol's name and its scheme; the provider's name, its client library,
// its types and its dialect. Risk: an engine, a studio or a guide that
// quietly speaks the first piece's language, so a second piece added later
// finds generic code shaped for another.
test("A piece named by its name or its words is found", () => {
  assert.deepEqual(named("A Siemens PLC"), ["Siemens:Siemens"]);
  assert.deepEqual(named("an S7-1500 in TIA Portal"), ["Siemens:S7"]);
  assert.deepEqual(named("piece.opcUa.endpointUrl at opc.tcp://h:4840"), ["OpcUa:opcUa"]);
  assert.deepEqual(named("OPC UA over SQL Server"), ["OpcUa:OPC UA", "SqlServer:SQL Server"]);
  assert.deepEqual(named("SqlClient, SqlDbType, nvarchar(64), OPENJSON, FOR JSON"), ["SqlServer:SqlClient"]);
  assert.deepEqual(named("SQL server's name"), ["SqlServer:SQL server"]);
  assert.deepEqual(named("SiemensController and TiaImport"), ["Siemens:Siemens"]);
  assert.deepEqual(named("UseSqlServerProvider, sqlServerX"), ["SqlServer:SqlServer"]);
  assert.deepEqual(named("S7_1500 nvarcharX docs/pieces/opcua.md"), ["Siemens:S7", "OpcUa:opcua", "SqlServer:nvarchar"]);
  assert.deepEqual(named("IOpcUaDialect, ISqlServerThing, XMLSiemensReader"), ["Siemens:Siemens", "OpcUa:OpcUa", "SqlServer:SqlServer"]);
  assert.deepEqual(named("OPC_UA and SQL_SERVER"), ["OpcUa:OPC_UA", "SqlServer:SQL_SERVER"]);
});

// Rule: a word that only starts or ends with a piece's word, or a generic
// word near one, is not a piece. Risk: a guard that cries wolf on ordinary words gets
// switched off.
test("Words that only look like a piece's pass", () => {
  assert.deepEqual(named("A database server, a protocol's address, a controller"), []);
  assert.deepEqual(named("RS7 topcua tiara mysql server"), []);
});

// Rule: the guard reads the generic text files of the contracts, the engine,
// the studio, its page and the general documents; it leaves the pieces'
// projects, the hosting that names them, the tests, the translations, the
// page's unit tests, non-text files, the documents of the pieces and a
// browser test named after a piece, which is that piece's. Risk: a guard
// that misses the generic code, or one that forbids a piece to name itself.
test("Only the generic text files are read", () => {
  for (const path of [
    "src/DataRelay.Engine/Runtime/StationRunner.cs",
    "src/DataRelay.Contracts/StepConfig.cs",
    "src/DataRelay.WebStudio/web/src/stations.ts",
    "src/DataRelay.WebStudio/web/e2e/settings.spec.ts",
    "docs/integrators.md",
  ]) {
    assert.equal(isScanned(path), true, path);
  }
  for (const path of [
    "src/DataRelay.Controllers.Siemens/SiemensTypes.cs",
    "src/DataRelay.Engine.Hosting/EngineSetup.cs",
    "tests/DataRelay.Engine.Tests/Runtime/ProgramRunnerTests.cs",
    "src/DataRelay.WebStudio/web/src/i18n/en.ts",
    "src/DataRelay.WebStudio/web/src/catalog.test.ts",
    "src/DataRelay.WebStudio/web/src/fonts/barlow.woff2",
    "docs/pieces/siemens.md",
    "src/DataRelay.WebStudio/web/e2e/siemens.spec.ts",
    "src/DataRelay.WebStudio/web/e2e/opcua-siemens.spec.ts",
  ]) {
    assert.equal(isScanned(path), false, path);
  }
});

// Rule: a scanned file that names a piece is reported line by line, unless it
// is an exception; an exception that no longer names a piece, or is no longer
// a scanned file, is reported too, so the list only shrinks. Risk: an
// exception that outlives its reason and hides the next piece name written in
// that file.
test("Piece names are reported, and stale exceptions too", () => {
  const files = new Map([
    ["src/DataRelay.Engine/A.cs", "// generic\n// on SQL Server\n"],
    ["src/DataRelay.Engine/B.cs", "// Siemens on purpose\n"],
    ["src/DataRelay.Engine/C.cs", "// nothing left\n"],
  ]);
  const excepted = { "src/DataRelay.Engine/B.cs": "why", "src/DataRelay.Engine/C.cs": "why", "src/DataRelay.Engine/Gone.cs": "why" };

  assert.deepEqual(problemsOf(files, excepted), [
    'src/DataRelay.Engine/A.cs:2: names the piece SqlServer ("SQL Server") in generic code or text',
    "src/DataRelay.Engine/C.cs:1: is an exception of scripts/piece-guards.mjs but names no piece: remove it from the list",
    "src/DataRelay.Engine/Gone.cs:1: is an exception of scripts/piece-guards.mjs but is not a scanned file: remove it from the list",
  ]);
});

// Rule: every piece's project, a bridge by both its ends, has words the guard
// looks for. Risk: a new controller, protocol, provider or probe whose name
// the guard does not know, so generic code may name it unseen.
test("A piece without words is reported", () => {
  const paths = [
    "src/DataRelay.Controllers.Siemens/A.cs",
    "src/DataRelay.Protocols.OpcUa.Siemens/B.cs",
    "src/DataRelay.Databases.Postgres/C.cs",
    "src/DataRelay.Protocols.Modbus.Siemens/D.cs",
    "src/DataRelay.Probes.Snmp.Siemens/E.cs",
    "src/DataRelay.Probes.Mdns/F.cs",
    "src/DataRelay.Engine/G.cs",
  ];
  assert.deepEqual(piecesWithoutWords(paths), ["Postgres", "Modbus.Siemens", "Mdns"]);
});
