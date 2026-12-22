import { describe, expect, it } from "vitest";
import common from "./commonPasswords.json";
import shared from "./passwordCases.json";
import { copyPasswordProblems } from "./copyPassword";

describe("copyPasswordProblems", () => {
  // The page reports exactly the rules the server reports, for every case of
  // passwordCases.json, which the server's tests read too: 15 to 128 NFC
  // characters, the four Unicode classes, at most three equal characters in
  // a row, no common password, no context word of three characters or more.
  // Risk: a page that ticks every rule while the server refuses the
  // password, or the other way round.
  it.each(shared.cases)("$why", ({ password, context, problems }) => {
    expect(copyPasswordProblems(password, context)).toEqual(problems);
  });

  // Every entry of the common list is refused, and the list holds only
  // entries that break no other rule, so each is refused for being common
  // alone. Risk: a list entry the other rules already refuse, which would
  // hide a broken comparison behind them.
  it("refuses every common password for being common alone", () => {
    for (const entry of common.entries) {
      expect(copyPasswordProblems(entry, [])).toEqual(["common"]);
    }
  });

  // A password holding a lone surrogate is refused as malformed alone,
  // wherever the surrogate stands, high or low. It is tested here because no
  // JSON parser of the build reads one from passwordCases.json. Risk: a
  // password that cannot be normalized reaching the encryption.
  it("refuses a lone surrogate as malformed alone", () => {
    expect(copyPasswordProblems("\ud800Correct-Horse-7Battery", [])).toEqual(["malformed"]);
    expect(copyPasswordProblems("Correct-Horse-7Battery\udfff", [])).toEqual(["malformed"]);
  });
});
