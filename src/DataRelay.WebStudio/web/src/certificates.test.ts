import { describe, expect, it } from "vitest";
import { commonName, fingerprintGroups, outOfDate } from "./certificates";

describe("fingerprintGroups", () => {
  // A fingerprint is written in byte pairs joined by colons, cut into groups of
  // four bytes, whatever its length; the groups joined by colons give back the
  // whole fingerprint, an odd last digit stays on its own and nothing is shown
  // for nothing. Risk: a fingerprint an operator cannot read against the PLC's
  // panel, or one that loses a digit.
  it("writes the hex in byte pairs, four bytes to a group", () => {
    const groups = fingerprintGroups("0F159454DFEA5E574B0775B546064FB379AD688A");
    expect(groups).toEqual(["0F:15:94:54", "DF:EA:5E:57", "4B:07:75:B5", "46:06:4F:B3", "79:AD:68:8A"]);
    expect(groups.join(":")).toBe("0F:15:94:54:DF:EA:5E:57:4B:07:75:B5:46:06:4F:B3:79:AD:68:8A");
    expect(fingerprintGroups("ABC")).toEqual(["AB:C"]);
    expect(fingerprintGroups("")).toEqual([]);
  });
});

describe("outOfDate", () => {
  // A certificate is expired after its last day and early before its first,
  // judged against the moment given, and fine between them, both ends
  // included. Risk: a PLC trusted on a certificate that no longer holds, or
  // one shown as broken while it is valid.
  it("judges the dates against the moment given", () => {
    const dates = { notBefore: "2026-01-01T00:00:00Z", notAfter: "2027-01-01T00:00:00Z" };
    expect(outOfDate(dates, Date.parse("2026-06-01T00:00:00Z"))).toBeNull();
    expect(outOfDate(dates, Date.parse("2026-01-01T00:00:00Z"))).toBeNull();
    expect(outOfDate(dates, Date.parse("2027-01-01T00:00:01Z"))).toBe("expired");
    expect(outOfDate(dates, Date.parse("2025-12-31T23:59:59Z"))).toBe("early");
  });
});

describe("commonName", () => {
  // A certificate is called by its common name wherever it stands in the
  // subject, trimmed, and by the whole subject when it has none. Risk: a
  // dialog that names the wrong part of a certificate, or names nothing.
  it("takes the common name, or the whole subject", () => {
    expect(commonName("CN=Line1 PLC, O=OPC Foundation")).toBe("Line1 PLC");
    expect(commonName("O=Acme, CN= Press 4 , C=IT")).toBe("Press 4");
    expect(commonName("O=Acme, C=IT")).toBe("O=Acme, C=IT");
  });
});
