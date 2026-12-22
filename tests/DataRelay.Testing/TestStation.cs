namespace DataRelay.Testing;

// A station of the test pieces as its file writes it, valid for TestCatalog:
// one transaction that reads a tag, passes it to a procedure and answers.
// The tests that are not about a station's content start from it.
public static class TestStation
{
    public static string Json(string name = "Line1", string credential = "plant") =>
        $$"""
        {
          "name": "{{name}}",
          "controller": "Test",
          "plc": { "test": { "host": "plc" } },
          "database": { "credential": "{{credential}}", "test": {} },
          "timeouts": { "readMs": 500, "executeMs": 5000, "writeMs": 500 },
          "transactions": [
            {
              "name": "T",
              "start": { "compare": { "tag": { "address": "Plc/Trigger", "type": "Small" }, "is": "Equal", "value": "1" } },
              "steps": [
                { "read": { "tags": [ { "as": "In", "address": "Plc/In", "type": "Count" } ] } },
                { "execute": { "procedureName": "dbo.T", "inputs": [ { "parameter": "In", "type": "whole", "from": "In" } ] } }
              ],
              "end": {
                "done": { "address": "Plc/Done", "type": "Flag" },
                "error": { "address": "Plc/Error", "type": "Flag" },
                "errorCode": { "address": "Plc/ErrorCode", "type": "Count" },
                "errorMessage": { "address": "Plc/ErrorMessage", "type": "Note", "maxLength": 100 },
                "reset": [ { "address": "Plc/Trigger", "type": "Small", "value": "0" } ]
              }
            }
          ]
        }
        """;
}
