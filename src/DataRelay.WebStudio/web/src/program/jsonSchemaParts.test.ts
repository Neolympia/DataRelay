import { describe, expect, it } from "vitest";
import { parseJSON5DocumentState, parseYAMLDocumentState, renderMarkdown } from "./jsonSchemaParts";

describe("renderMarkdown", () => {
  // A tooltip's text is escaped whole before it becomes HTML, the value
  // typed in a validation message included. Risk: a value in a station's
  // file that runs as markup in the editor of whoever opens it.
  it("escapes every character that HTML reads", () => {
    expect(renderMarkdown(`<img src=x onerror="a('b')"> & more`)).toBe("&lt;img src=x onerror=&quot;a(&#39;b&#39;)&quot;&gt; &amp; more");
  });

  // The `code` spans of the library's types and messages stay code, after
  // the escaping, so what they hold is escaped too. Risk: tooltips that
  // show back-quotes, or code that carries markup.
  it("keeps code spans as code", () => {
    expect(renderMarkdown("Expected `string` but received `<b>`")).toBe("Expected <code>string</code> but received <code>&lt;b&gt;</code>");
  });
});

// The parsers of the formats the editor does not read fail with their reason
// if ever reached. Risk: a YAML or JSON5 mode switched on by an update of
// the library that would silently read nothing.
it("refuses the formats other than JSON", () => {
  expect(() => parseYAMLDocumentState()).toThrow("JSON only");
  expect(() => parseJSON5DocumentState()).toThrow("JSON only");
});
