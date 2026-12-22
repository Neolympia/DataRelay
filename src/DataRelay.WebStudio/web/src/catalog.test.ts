import { describe, expect, it } from "vitest";
import { type Catalog, controllerOf, keepsPlcCertificates, type ProtocolInfo, protocolFor, protocolOf, providerOf, sectionLabels } from "./catalog";

const protocol = (name: string, mostArrayElements: number, controllers: string[]): ProtocolInfo => ({
  name,
  label: name,
  path: `Plc.${name}`,
  controllers,
  mostArrayElements,
  overclockIntervals: [],
  findsLength: false,
  keepsCertificates: false,
  address: { key: "host", path: "Plc.Host", label: "Host", hint: null, choices: [], unset: "", protection: null },
  fields: [],
  advised: {},
});

const known: Catalog = {
  controllers: [
    { name: "Siemens", label: "piece.siemens", page: false, types: [{ name: "DInt", takesLength: false, longestText: null }] },
    { name: "Other", label: "Other", page: false, types: [] },
  ],
  protocols: [protocol("opcUa", 65535, ["Siemens"]), protocol("other", 10, ["Other"])],
  providers: [
    { name: "sqlServer", label: "piece.sqlServer", path: "Database.SqlServer", parameterType: "piece.sqlServer.parameterType" },
    { name: "other", label: "Other", path: "Database.Other", parameterType: "Other type" },
  ],
  probes: [],
};

describe("a station's pieces in the catalog", () => {
  // Rule: a station's controller is the catalog's of the same name in the
  // same case, as the server reads "controller"; none otherwise. Tried with
  // Siemens, siemens and no controller. Risk: an editor offering the types
  // of a controller the server refuses the station for.
  it("finds the controller by its name in its case", () => {
    expect(controllerOf(known, "Siemens")?.name).toBe("Siemens");
    expect(controllerOf(known, "siemens")).toBeNull();
    expect(controllerOf(known, undefined)).toBeNull();
  });

  // Rule: a station's protocol is the one section of its "plc" part, named
  // whatever its case, as the server reads it; no section, one the catalog
  // lacks, or two of any name, name none. Tried with opcUa, OPCUA, no part,
  // an empty part, an unknown section, two known sections and a known one
  // beside an unknown one. Risk: an editor applying one protocol's limits to
  // a station the server reads with another, or none.
  it("finds the protocol by the one section of the plc part", () => {
    expect(protocolOf(known, { opcUa: {} })?.mostArrayElements).toBe(65535);
    expect(protocolOf(known, { OPCUA: {} })?.name).toBe("opcUa");
    expect(protocolOf(known, undefined)).toBeNull();
    expect(protocolOf(known, {})).toBeNull();
    expect(protocolOf(known, { modbus: {} })).toBeNull();
    expect(protocolOf(known, { opcUa: {}, other: {} })).toBeNull();
    expect(protocolOf(known, { opcUa: {}, modbus: {} })).toBeNull();
  });

  // Rule: a station's provider is the one section of its "database" part
  // beside the credential, the section and the credential each named
  // whatever its case, as the server reads them; no section, one the
  // catalog lacks, or two, name none. Tried with sqlServer beside a
  // credential and beside a Credential, SQLSERVER, the credential alone, no
  // part, an unknown section and two known sections. Risk: a parameter's
  // type labelled in the words of a database the station does not run on.
  it("finds the provider by the one section of the database part beside the credential", () => {
    expect(providerOf(known, { credential: "line", sqlServer: {} })?.name).toBe("sqlServer");
    expect(providerOf(known, { Credential: "line", sqlServer: {} })?.name).toBe("sqlServer");
    expect(providerOf(known, { SQLSERVER: {} })?.name).toBe("sqlServer");
    expect(providerOf(known, { credential: "line" })).toBeNull();
    expect(providerOf(known, undefined)).toBeNull();
    expect(providerOf(known, { oracle: {} })).toBeNull();
    expect(providerOf(known, { sqlServer: {}, other: {} })).toBeNull();
  });

  // Rule: every protocol's and provider's section, and every field of a
  // protocol's section, address included, is labelled by the path the
  // server names it with; without a catalog nothing is. Risk: a finding
  // about a section or its field shown by the file's name for it, or under
  // another piece's label.
  it("labels each section and each field of a protocol's section by its path", () => {
    const fielded = { ...known, protocols: [{ ...known.protocols[0], fields: [{ ...known.protocols[0].address, path: "Plc.opcUa.Mode", label: "Mode" }] }] };

    expect(sectionLabels(fielded)).toEqual({
      "Plc.opcUa": "opcUa",
      "Plc.Host": "Host",
      "Plc.opcUa.Mode": "Mode",
      "Database.SqlServer": "piece.sqlServer",
      "Database.Other": "Other",
    });
    expect(sectionLabels(null)).toEqual({});
    expect(sectionLabels(undefined)).toEqual({});
  });

  // Rule: a new station of a controller is reached with the first protocol
  // that speaks to it, and with the first of all when none does or no
  // controller is named, as the server picks it. Risk: a dialog asking for
  // one protocol's address while the server writes another's section.
  it("picks the protocol a new station of the controller would have", () => {
    expect(protocolFor(known, "Other")?.name).toBe("other");
    expect(protocolFor(known, "Siemens")?.name).toBe("opcUa");
    expect(protocolFor(known, "Unknown")?.name).toBe("opcUa");
    expect(protocolFor(known, undefined)?.name).toBe("opcUa");
  });

  // Rule: the PLCs' certificates are shown when any protocol keeps them, or
  // while the catalog is unknown or could not be read; not when none does.
  // Tried with neither protocol keeping them, the second keeping them, and
  // the catalog unknown and unread. Risk: certificates to decide on that the
  // page hides, or empty lists for a product that has none.
  it("tells whether any protocol keeps the PLCs' certificates", () => {
    const second = { ...known, protocols: [known.protocols[0], { ...known.protocols[1], keepsCertificates: true }] };

    expect(keepsPlcCertificates(known)).toBe(false);
    expect(keepsPlcCertificates(second)).toBe(true);
    expect(keepsPlcCertificates(undefined)).toBe(true);
    expect(keepsPlcCertificates(null)).toBe(true);
  });
});
