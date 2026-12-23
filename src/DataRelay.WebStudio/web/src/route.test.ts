import { describe, expect, it } from "vitest";
import { parseRoute, routeHash, settings, versions } from "./route";
import { test } from "@fast-check/vitest";
import * as fc from "fast-check";

describe("route", () => {
  // The address after "#" gives the view and, only on the stations page, the
  // station opened; any other view carries no station, and an empty address
  // means no view. Risk: a reload or a pasted link landing on the wrong page
  // or station.
  it("reads the view and, on the stations page, the station opened", () => {
    expect(parseRoute("#/stations/line1")).toEqual({ view: "stations", station: "line1", inside: null });
    expect(parseRoute("#/stations")).toEqual({ view: "stations", station: null, inside: null });
    expect(parseRoute("#/users/line1/Load")).toEqual({ view: "users", station: null, inside: null });
    expect(parseRoute("")).toEqual({ view: null, station: null, inside: null });
  });

  // On the stations page the address also gives the transaction opened inside
  // a station, and one is written only when a station is named. Risk: a link
  // to a transaction opening the station alone, or naming a transaction
  // without its station.
  it("reads the transaction opened inside a station", () => {
    expect(parseRoute("#/stations/line1/Load")).toEqual({ view: "stations", station: "line1", inside: "Load" });
    expect(routeHash("stations", "line1", "Load")).toBe("#/stations/line1/Load");
    expect(routeHash("stations", null, "Load")).toBe("#/stations");
  });

  // Inside a station the address may open its settings or its versions
  // instead of a transaction, and a transaction called as one of those pages,
  // with or without the colon of its segment, still opens that transaction.
  // Risk: a transaction whose name hides it behind one of the station's own
  // pages, or a link to one of them opening a transaction.
  it("tells a station's own pages from a transaction of any name", () => {
    expect(routeHash("stations", "line1", versions)).toBe("#/stations/line1/:versions");
    expect(parseRoute("#/stations/line1/:versions")).toEqual({ view: "stations", station: "line1", inside: versions });
    expect(parseRoute(routeHash("stations", "line1", ":versions"))).toEqual({ view: "stations", station: "line1", inside: ":versions" });
    expect(routeHash("stations", "line1", settings)).toBe("#/stations/line1/:settings");
    expect(parseRoute("#/stations/line1/:settings")).toEqual({ view: "stations", station: "line1", inside: settings });
    expect(parseRoute(routeHash("stations", "line1", ":settings"))).toEqual({ view: "stations", station: "line1", inside: ":settings" });
    expect(parseRoute(routeHash("stations", "line1", "settings"))).toEqual({ view: "stations", station: "line1", inside: "settings" });
    expect(routeHash("stations", null, settings)).toBe("#/stations");
  });

  // A station or transaction name with spaces, accents, slashes or hashes
  // survives being written into the address and read back unchanged. Risk: a
  // station whose name cannot be reopened after a reload.
  it("carries any station name there and back", () => {
    const name = "Pressa già 3/ovest";

    expect(parseRoute(routeHash("stations", name, "#1 carico/scarico"))).toEqual({
      view: "stations",
      station: name,
      inside: "#1 carico/scarico",
    });
  });

  // An address typed by hand with broken percent-encoding is read as it is,
  // never thrown on. Risk: the whole page failing to load because of a
  // malformed link.
  it("does not trip over an address typed by hand", () => {
    expect(parseRoute("#/stations/%E0%A4%A")).toEqual({ view: "stations", station: "%E0%A4%A", inside: null });
  });
});

// Any station or transaction name a file can hold - slashes, percent signs,
// hashes, blanks, any script - goes into the address and comes back as the
// same name, so a reload or the back button lands on the same page.
describe("an address", () => {
  const name = fc.string({ unit: "binary", minLength: 1 });

  // Any station and transaction name, however odd its characters, goes into
  // the address and comes back as the same pair. Risk: a reload or the back
  // button landing on another station, or on none.
  test.prop([name, name], { numRuns: 500 })("brings back the station and the transaction it was made for", (station, transaction) => {
    expect(parseRoute(routeHash("stations", station, transaction))).toEqual({ view: "stations", station, inside: transaction });
  });
});
