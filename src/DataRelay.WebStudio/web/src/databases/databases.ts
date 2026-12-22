import type { ComponentProps } from "react";
import { read, send, type Outcome } from "../access";
import type { Key } from "../i18n/en";
import type { StatusMark } from "../StatusMark";

// DataKeyState on the server.
type DataKeyState = "Absent" | "Usable" | "Unreadable" | "OutOfReach" | "Locked";

// ConnectionStanding on the server.
type ConnectionStanding = "Online" | "Unreachable" | "CertificateRefused" | "LoginRefused" | "DatabaseRefused";

// ConnectionParts on the server: never the password. Without a login, it connects as
// the account DataRelay runs as.
type ConnectionParts = { server: string; database: string | null; login: string | null; trustCertificate: boolean };

// CredentialView on the server. The page calls a credential by what it opens, a
// database; the provider and the connection are null unless it is kept and reads.
export type Database = {
  name: string;
  state: "Absent" | "Sealed" | "Unreadable";
  provider: string | null;
  connection: { parts: ConnectionParts; holdsMore: boolean } | null;
  stations: string[];
};

// ProviderView on the server: the name a credential keeps, and the label, the key of
// its text.
export type Provider = { name: string; label: string };

// CredentialList on the server; providers, those a database can be on.
export type DatabaseList = { keyState: DataKeyState; providers: Provider[]; credentials: Database[] };

// ConnectionAnswer on the server; detail, the database driver's own message.
export type Answer = { standing: ConnectionStanding; detail: string | null };

// DatabaseStanding on the server.
export type Standing = Answer & { name: string; checkedAt: string };

// TypedConnection on the server: the whole connection string, or its parts.
export type TypedConnection = { provider: string } & (
  { value: string } | { server: string; database: string; login: string | null; password: string | null; trustCertificate: boolean }
);

export const readDatabases = () => read<DatabaseList>("/api/credentials");

export const readStandings = () => read<Standing[]>("/api/credentials/standings");

const at = (name: string) => `/api/credentials/${encodeURIComponent(name)}`;

export const checkDatabase = (name: string): Promise<Outcome<Standing>> => send(`${at(name)}/check`);

export const tryConnection = (typed: TypedConnection): Promise<Outcome<Answer>> => send("/api/credentials/check", typed);

export const setDatabase = (name: string, typed: TypedConnection): Promise<Outcome<DatabaseList>> => send(at(name), typed, "PUT");

export const removeDatabase = (name: string): Promise<Outcome<DatabaseList>> => send(at(name), undefined, "DELETE");

// Whether a connection can be saved now: not while the data key is locked or will not open.
export function keyWritable(state: DataKeyState): boolean {
  return state === "Usable" || state === "Absent";
}

// Case does not tell names apart: a station may spell one otherwise than it is kept.
export function sameName(one: string, other: string): boolean {
  return one.toUpperCase() === other.toUpperCase();
}

type Look = { shape: ComponentProps<typeof StatusMark>["shape"]; mark: string; word: string; text: Key; hint: Key | null };

const failed = { shape: "diamond", mark: "text-hot", word: "text-hot" } as const;

const standingLooks: Record<ConnectionStanding, Look> = {
  Online: { shape: "filled", mark: "text-acid", word: "text-text-muted", text: "databases.standing.Online", hint: null },
  Unreachable: { ...failed, text: "databases.standing.Unreachable", hint: "databases.hint.Unreachable" },
  CertificateRefused: { ...failed, text: "databases.standing.CertificateRefused", hint: "databases.hint.CertificateRefused" },
  LoginRefused: { ...failed, text: "databases.standing.LoginRefused", hint: "databases.hint.LoginRefused" },
  DatabaseRefused: { ...failed, text: "databases.standing.DatabaseRefused", hint: "databases.hint.DatabaseRefused" },
};

const checking: Look = { shape: "half", mark: "text-cyan", word: "text-text-muted", text: "databases.checking", hint: null };
const notSet: Look = { shape: "warn", mark: "text-warn", word: "text-warn", text: "databases.notSet", hint: "databases.notSetHint" };
const unreadable: Look = { ...failed, text: "databases.unreadable", hint: "databases.unreadableHint" };

export const lookOfAnswer = (answer: Answer): Look => standingLooks[answer.standing];

// How a database stands, as a mark, a word and what to do about it: first whether its
// connection is there to use, then what the database answered.
export function lookOf(database: Database, standing: Standing | undefined): Look {
  if (database.state !== "Sealed") {
    return database.state === "Absent" ? notSet : unreadable;
  }
  return standing === undefined ? checking : lookOfAnswer(standing);
}
