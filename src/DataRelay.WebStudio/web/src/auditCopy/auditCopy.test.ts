import { describe, expect, it } from "vitest";
import { english, translate } from "../i18n/core";
import { copyLooks, sinceText, statusKey, usualPort, type AuditCopyStatus } from "./auditCopy";

const status = (state: AuditCopyStatus["state"], problem: AuditCopyStatus["problem"] = null): AuditCopyStatus => ({
  state,
  problem,
  since: null,
  copiedThrough: 0,
});

describe("statusKey", () => {
  // Rule: each state of the copy has a sentence of its own, and a lost copy
  // says why when the server knows - unreachable, certificate, settings,
  // local - and falls back to the general sentence when it does not. Tried
  // with every state and every problem. Risk: a lost copy reported as healthy,
  // or the reason of one problem shown for another.
  it("names the sentence for the state and the reason", () => {
    expect(statusKey(status("Off"))).toBe("auditCopy.state.Off");
    expect(statusKey(status("Connecting"))).toBe("auditCopy.state.Connecting");
    expect(statusKey(status("Copying"))).toBe("auditCopy.state.Copying");
    expect(statusKey(status("Lost"))).toBe("auditCopy.state.Lost");
    expect(statusKey(status("Lost", "Unreachable"))).toBe("auditCopy.problem.Unreachable");
    expect(statusKey(status("Lost", "Certificate"))).toBe("auditCopy.problem.Certificate");
    expect(statusKey(status("Lost", "Settings"))).toBe("auditCopy.problem.Settings");
    expect(statusKey(status("Lost", "Local"))).toBe("auditCopy.problem.Local");
  });

  // Rule: the sentence of a copy that goes well carries the entry it has
  // reached, and one that is lost carries the time since. Tried with entry
  // 42 and a given instant, in English. Risk: a placeholder left unfilled,
  // so the page shows braces instead of the number.
  it("fills in the entry and the time", () => {
    expect(translate(english, "auditCopy.state.Copying", { when: "x", sequence: 42 })).toContain("entry 42");
    expect(translate(english, "auditCopy.problem.Unreachable", { when: "noon", sequence: 0 })).toContain("since noon");
  });
});

describe("copyLooks", () => {
  // Rule: the auditor is warned, by the amber triangle, when the copy is off
  // or lost, and not when it is being made or being connected. Tried with
  // each state. Risk: a missing copy passing unseen, so a rewritten log is
  // taken for proven, or a healthy one raising an alarm every time the page
  // opens.
  it("warns only for a copy off or lost", () => {
    const warns = (state: AuditCopyStatus["state"]) => copyLooks[state].shape === "warn" && copyLooks[state].colour === "text-warn";
    expect(warns("Off")).toBe(true);
    expect(warns("Lost")).toBe(true);
    expect(warns("Connecting")).toBe(false);
    expect(warns("Copying")).toBe(false);
  });
});

describe("sinceText", () => {
  // Rule: the moment is written by Intl in the reader's language, and a
  // status without one gives a dash. Tried with an instant and with none.
  // Risk: the raw ISO text shown to the reader, or the word "Invalid Date".
  it("formats the instant or gives a dash", () => {
    const lost: AuditCopyStatus = { state: "Lost", problem: "Unreachable", since: "2026-11-04T10:30:00Z", copiedThrough: 3 };
    expect(sinceText(lost, "en")).toMatch(/2026/);
    expect(sinceText(lost, "en")).not.toContain("T10:30");
    expect(sinceText(status("Off"), "en")).toBe("—");
  });
});

describe("usualPort", () => {
  // Rule: the port proposed is the one RFC 5425 assigns to syslog over TLS,
  // 6514. Risk: the plain syslog port 514 proposed, which sends the log in
  // clear.
  it("is the port of syslog over TLS", () => {
    expect(usualPort).toBe(6514);
  });
});
