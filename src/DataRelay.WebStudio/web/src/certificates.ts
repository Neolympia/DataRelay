import { read, send } from "./access";

// A PLC certificate as the engine lists it (PlcCertificate on the server).
export type PlcCertificate = {
  thumbprint: string;
  sha256: string;
  subject: string;
  issuer: string;
  applicationUri: string | null;
  notBefore: string;
  notAfter: string;
  standing: "Rejected" | "Trusted";
  revocationListMissing: boolean;
  stations: string[];
};

export function listCertificates(): Promise<PlcCertificate[] | null> {
  return read<PlcCertificate[]>("/api/certificates");
}

// One certificate of DataRelay's own identity (OwnCertificateView on the
// server). protocol is the label of the one a PLC trusts it for, the key of
// its text, and keyType the key type it keeps one certificate for; both null
// for HTTPS.
export type OwnCertificate = {
  protocol: string | null;
  keyType: string | null;
  sha256: string;
  subject: string;
  notBefore: string;
  notAfter: string;
  expired: boolean;
};

export function listOwnCertificates(): Promise<OwnCertificate[] | null> {
  return read<OwnCertificate[]>("/api/certificates/own");
}

const path = (thumbprint: string, change: string) => `/api/certificates/${encodeURIComponent(thumbprint)}/${change}`;

export const certificates = {
  trust: (thumbprint: string, reason: string) => send(path(thumbprint, "trust"), { reason }),
  distrust: (thumbprint: string, reason: string) => send(path(thumbprint, "distrust"), { reason }),
  discard: (thumbprint: string, reason: string) => send(path(thumbprint, "discard"), { reason }),
};

// A fingerprint in byte pairs, as most tools print it, cut into groups of four bytes so
// it can be read against the PLC's panel a group at a time. Joined by colons, the groups
// are the whole fingerprint as the PLC's own tools show it.
export function fingerprintGroups(hex: string): string[] {
  const pairs = hex.match(/.{1,2}/g) ?? [];
  return Array.from({ length: Math.ceil(pairs.length / 4) }, (_, group) => pairs.slice(group * 4, group * 4 + 4).join(":"));
}

// Whether a certificate is outside its dates at the moment given, judged against the
// moment the list was read rather than the clock while drawing.
export function outOfDate(certificate: { notBefore: string; notAfter: string }, now: number): "expired" | "early" | null {
  if (new Date(certificate.notAfter).getTime() < now) {
    return "expired";
  }
  return new Date(certificate.notBefore).getTime() > now ? "early" : null;
}

// The name a person knows a certificate by: its common name, or the whole
// subject when it has none.
export function commonName(subject: string): string {
  return /(?:^|,\s*)CN=([^,]+)/.exec(subject)?.[1]?.trim() ?? subject;
}
