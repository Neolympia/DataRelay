import { useEffect, useState } from "react";
import type { ControllerPage } from "../../../DataRelay.Engine/Pieces/ControllerPage";
import { studioFetch } from "./access";

// The pieces the server has, as /api/catalog tells them: what a station's
// controller and protocol allow and how they are set, so the page holds no
// copy of a piece's types, limits or fields to fall out of step with the
// engine. A label or a hint is the key of a text on the page.

// A PLC type as the controller names it; a text's length is declared by
// the tag, up to longestText when the controller sets a ceiling.
export type PlcTypeInfo = { name: string; takesLength: boolean; longestText: number | null };

// Page: whether the controller has a script for the page (controllerPage).
export type ControllerInfo = { name: string; label: string; page: boolean; types: PlcTypeInfo[] };

// How well one choice of a field protects the link to the PLC, as its
// protocol ranks it.
export type ProtectionLevel = "Standard" | "High" | "Highest";

// A field of a protocol's section: its key in the file, the path its
// problems carry, the values it takes (none when typed), what the server
// reads when the file leaves it out and, for a field that chooses how the
// link is protected, how well each choice does.
export type SectionFieldInfo = {
  key: string;
  path: string;
  label: string;
  hint: string | null;
  choices: string[];
  unset: string;
  protection: Record<string, ProtectionLevel> | null;
};

// Beside its sessions, a protocol may find a text's length through writes
// the PLC refuses, and keep the PLCs' certificates. Path is where the
// problems of its section are named. Advised is what a new station's section
// holds in each of its fields.
export type ProtocolInfo = {
  name: string;
  label: string;
  path: string;
  controllers: string[];
  mostArrayElements: number;
  overclockIntervals: number[];
  findsLength: boolean;
  keepsCertificates: boolean;
  address: SectionFieldInfo;
  fields: SectionFieldInfo[];
  advised: Record<string, string | null>;
};

// A database provider, with where the problems of its section are named and
// the label of its parameters' type, in its own words.
export type ProviderInfo = { name: string; label: string; path: string; parameterType: string };

// A probe of the search of devices, with what it may be asked for one.
type ProbeInfo = { name: string; label: string; fields: Omit<SectionFieldInfo, "path" | "protection">[] };

export type Catalog = { controllers: ControllerInfo[]; protocols: ProtocolInfo[]; providers: ProviderInfo[]; probes: ProbeInfo[] };

// Fetched once for the page's lifetime: it changes only with the product. A
// fetch that failed is forgotten, so the next one asks again.
let request: Promise<Catalog | null> | null = null;

function catalog(): Promise<Catalog | null> {
  request ??= studioFetch("/api/catalog")
    .then((response) => (response.ok ? (response.json() as Promise<Catalog>) : null))
    .catch(() => null)
    .then((read) => {
      if (read === null) {
        request = null;
      }
      return read;
    });
  return request;
}

// The catalog once it has arrived: undefined until then, null when it could
// not be read.
export function useCatalog(): Catalog | null | undefined {
  const [known, setKnown] = useState<Catalog | null | undefined>(undefined);
  useEffect(() => {
    let current = true;
    void catalog().then((read) => {
      if (current) {
        setKnown(read);
      }
    });
    return () => {
      current = false;
    };
  }, []);
  return known;
}

// The controller as the file names it, in its case.
export function controllerOf(known: Catalog, name: string | undefined): ControllerInfo | null {
  return known.controllers.find((controller) => controller.name === name) ?? null;
}

// A controller's script for the page, loaded once when first asked for:
// what only the controller knows of its addresses and its tool's files. Null
// when it could not be loaded, and asked for again the next time, under
// another URL: the browser keeps a failed import of a URL as failed.
const pages = new Map<string, Promise<ControllerPage | null>>();
let failures = 0;

export function controllerPage(name: string): Promise<ControllerPage | null> {
  let loading = pages.get(name);
  if (loading === undefined) {
    const retry = failures === 0 ? "" : `?retry=${failures}`;
    loading = (import(/* @vite-ignore */ `/api/catalog/controllers/${encodeURIComponent(name)}/page.js${retry}`) as Promise<{ default: ControllerPage }>)
      .then((module) => module.default)
      .catch(() => {
        failures++;
        pages.delete(name);
        return null;
      });
    pages.set(name, loading);
  }
  return loading;
}

// The protocol is the one section of the station's "plc" part, which the
// file names whatever its case; no section, or several of any name, name no
// protocol, as the server reads it.
export function protocolOf(known: Catalog, plc: object | undefined): ProtocolInfo | null {
  const keys = Object.keys(plc ?? {});
  return keys.length === 1 ? (known.protocols.find((protocol) => protocol.name.toLowerCase() === keys[0].toLowerCase()) ?? null) : null;
}

// The provider is the one section of the station's "database" part beside
// its credential, named whatever its case, as the server reads it.
export function providerOf(known: Catalog, database: object | undefined): ProviderInfo | null {
  const keys = Object.keys(database ?? {}).filter((key) => key.toLowerCase() !== "credential");
  return keys.length === 1 ? (known.providers.find((provider) => provider.name.toLowerCase() === keys[0].toLowerCase()) ?? null) : null;
}

// The label of each section of the catalog's pieces and of each field of a
// protocol's section, by the path the server names it with, so that a
// finding about it reads as the form shows it.
export function sectionLabels(known: Catalog | null | undefined): Record<string, string> {
  const labels: Record<string, string> = {};
  for (const protocol of known?.protocols ?? []) {
    labels[protocol.path] = protocol.label;
    for (const field of [protocol.address, ...protocol.fields]) {
      labels[field.path] = field.label;
    }
  }
  for (const provider of known?.providers ?? []) {
    labels[provider.path] = provider.label;
  }
  return labels;
}

// Whether a protocol keeps the PLCs' certificates, so there are any to
// decide on; while the catalog is unknown, as if one did, since the server
// still answers for them.
export function keepsPlcCertificates(known: Catalog | null | undefined): boolean {
  return known ? known.protocols.some((protocol) => protocol.keepsCertificates) : true;
}

// The protocol a new station of the controller is reached with, as the
// server picks it: the first that speaks to it, or the first of all.
export function protocolFor(known: Catalog, controller: string | undefined): ProtocolInfo | null {
  return known.protocols.find((protocol) => controller !== undefined && protocol.controllers.includes(controller)) ?? known.protocols[0] ?? null;
}
