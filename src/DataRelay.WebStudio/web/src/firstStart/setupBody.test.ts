import { describe, expect, it } from "vitest";
import { asksForCode, setupBody } from "./setupBody";

describe("asksForCode", () => {
  // Rule: the field for the one-time code opens on the refusal that asks for
  // it, from another computer, and on no other, the one for missing accounts
  // included, for which no code exists. Risk: a form that says a code is needed
  // and has nowhere to type it, or that asks for one nobody can find.
  it("opens the field on the refusal that asks for the code", () => {
    expect(["access.setupNeedsCode", "access.setupAccountsMissing", "access.setupBusy", null].map(asksForCode)).toEqual([true, false, false, false]);
  });
});

const fields = { name: "ada", password: "a long sentence here", code: "", language: "en" };

describe("setupBody", () => {
  // Rule: the first account asks for the data key under its password
  // (keyPasswords: true) only when the choice was offered and the second
  // option (ask a password at every restart) is chosen; in every other
  // combination the field is absent, so the key stays opened by DataRelay.
  // Risk: a plant whose transactions stay stopped after a power cut because
  // the page asked for passwords nobody chose, or a choice silently ignored.
  it("asks for passwords only when offered and chosen", () => {
    expect(setupBody(fields, true, true).keyPasswords).toBe(true);
    expect(setupBody(fields, true, false).keyPasswords).toBeUndefined();
    expect(setupBody(fields, false, true).keyPasswords).toBeUndefined();
    expect(setupBody(fields, false, false).keyPasswords).toBeUndefined();
  });

  // Rule: an empty one-time code is left out of the request, a given one is
  // sent as typed. Risk: an empty code sent as a wrong code, refusing a
  // first account made on the computer DataRelay runs on.
  it("leaves out an empty code", () => {
    expect(setupBody(fields, false, false).code).toBeUndefined();
    expect(setupBody({ ...fields, code: "ABCDE-FGHIJ" }, false, false).code).toBe("ABCDE-FGHIJ");
  });
});
