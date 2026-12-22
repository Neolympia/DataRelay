import { describe, expect, it } from "vitest";
import { pairReady } from "./PasswordPair";

// A new password is ready only when it is typed and typed the same twice.
// Risk: an account locked out by a typing slip nobody saw.
describe("pairReady", () => {
  // A new password counts as ready only when both boxes are filled and hold
  // exactly the same text, case included. Risk: an account set with an
  // unnoticed typo that its owner can never sign in with.
  it("wants both typed and the same", () => {
    expect(pairReady({ password: "a long secret", repeat: "a long secret" })).toBe(true);
    expect(pairReady({ password: "a long secret", repeat: "a long secreT" })).toBe(false);
    expect(pairReady({ password: "", repeat: "" })).toBe(false);
  });
});
