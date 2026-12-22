import { describe, expect, it } from "vitest";
import { loadCatalogue, translate } from "./i18n/core";
import type { Key } from "./i18n/en";
import { explainFinding } from "./useFinding";

const italian = await loadCatalogue("it");

const inItalian = (key: Key, values?: Record<string, string | number>) => translate(italian, key, values);

describe("explainFinding", () => {
  // A finding whose code the page knows is shown in the reader's language,
  // with its values in the gaps. Risk: a configuration error that stays in
  // English, or shows its placeholders, for an operator who reads another
  // language.
  it("translates a known code and fills its values", () => {
    const finding = {
      path: "Transactions[0].Start.Compare.Value",
      code: "config.literal.invalid",
      message: "'x' is not a valid Int value.",
      values: { text: "x", type: "Int" },
    };
    expect(explainFinding(inItalian, finding)).toBe(translate(italian, "config.literal.invalid", { text: "x", type: "Int" }));
    expect(explainFinding(inItalian, finding)).not.toBe(finding.message);
  });

  // A family of values arrives by its name and is shown as the reader's
  // word for it, inside the translated sentence. Risk: "WholeNumber" printed
  // raw in the middle of an Italian sentence.
  it("translates the family of values a sentence names", () => {
    const finding = {
      path: "Transactions[0].Variables[0]",
      code: "config.scope.variableCannotHold",
      message: "",
      values: { name: "count", type: "Bool", family: "WholeNumber" },
    };
    expect(explainFinding(inItalian, finding)).toBe(
      translate(italian, "config.scope.variableCannotHold", { name: "count", type: "Bool", family: translate(italian, "config.family.WholeNumber") }),
    );
    expect(explainFinding(inItalian, finding)).not.toContain("WholeNumber");
  });

  // A protocol or a provider arrives by its label and is shown as the
  // label's text; a label the page has no text for is shown as it came.
  // Risk: "piece.sqlServer" printed raw in a sentence, or a piece the page
  // does not know named by nothing.
  it("translates the label of a protocol or a provider a sentence names", () => {
    const finding = {
      path: "Database.Credential",
      code: "config.secret.otherProvider",
      message: "",
      values: { name: "PlantDb", kept: "gone", provider: "piece.sqlServer" },
    };
    expect(explainFinding(inItalian, finding)).toBe(
      translate(italian, "config.secret.otherProvider", { name: "PlantDb", kept: "gone", provider: translate(italian, "piece.sqlServer") }),
    );
    expect(explainFinding(inItalian, finding)).not.toContain("piece.");
  });

  // A code the page does not know - a newer server, a code without its key -
  // shows the server's English sentence. Risk: a finding swallowed, or shown
  // as its bare code.
  it("shows the server's sentence for an unknown code", () => {
    const finding = { path: "Name", code: "config.notYetKnown", message: "Something is wrong." };
    expect(explainFinding(inItalian, finding)).toBe("Something is wrong.");
  });
});
