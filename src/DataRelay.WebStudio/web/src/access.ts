import type { Grant, OfferedRole, Role } from "./roles";
import type { Problem } from "./transactions";

// Who is signed in, and the calls to the API. Every call carries the
// studio's own header: the server refuses any without it, which is what keeps
// another page open in the same browser from reading or changing anything.
export type Access = {
  setupRequired: boolean;
  // There are stations and no account: only a terminal on the computer DataRelay
  // runs on makes the first.
  accountsMissing?: boolean;
  // A restore at the first start is in place and DataRelay starts again.
  restarting?: boolean;
  // The first account may put the data key under its password: offered only
  // on the computer DataRelay runs on, and only where the key can be.
  keyPasswordsOffered?: boolean;
  // The version is DataRelay's own, told only to who is signed in; offer, the roles and
  // grants they may give, empty for whoever manages no account.
  user: {
    name: string;
    language: string | null;
    still: boolean;
    role: Role;
    grants: Grant[];
    offer: OfferedRole[];
    capabilities: Capability[];
    version: string;
  } | null;
  lostKey?: LostKey;
  locked?: Locked;
};

// What the server lets the user do (Capability): the page shows a tab or a
// control by these, so a name spelt wrong here would hide it without a word.
export type Capability =
  | "ViewState"
  | "ViewConfiguration"
  | "EditConfiguration"
  | "ApplyConfiguration"
  | "ApproveStations"
  | "OperateStations"
  | "ManageCertificates"
  | "ManageUsers"
  | "ManageKeyCopy"
  | "ManageKeyPasswords"
  | "TakeSnapshots"
  | "RestoreSnapshots"
  | "ManageCredentials"
  | "ReadAudit"
  | "ViewAuditCopy"
  | "ManageAuditCopy"
  | "ManageFourEyes"
  | "TranslateLogs";

// LostKeyView on the server: there only while DataRelay runs with a data key
// that will not open, and nothing but the screen that says so answers.
export type LostKey = {
  lost: boolean;
  outOfReach: boolean;
  keeperUnreachable: string | null;
  keyFile: string;
  account: string;
  codeFile: string;
  setAsideIn: string;
  keptForDays: number;
};

// LockedView on the server: there only while the data key is kept under the
// administrators' passwords and none has unlocked it since the start; nothing
// but the screen that says so answers.
export type Locked = {
  shutForSeconds: number | null;
  codeLocation: string;
};

// Asked with nobody at the page, it does not lengthen the session
// (AskedByThePageItself on the server).
export async function readAccess(unattended = false): Promise<Access> {
  const response = await studioFetch("/api/access", unattended ? { headers: { "X-DataRelay-Unattended": "1" } } : {});
  return (await response.json()) as Access;
}

// What a page reads, or null when it cannot have it: refused, or no answer
// at all. Like send(), it never throws, so nothing waiting on it is left
// hanging; the caller reads again when the studio is back.
export async function read<T>(path: string): Promise<T | null> {
  try {
    const response = await studioFetch(path);
    return response.ok ? ((await response.json()) as T) : null;
  } catch {
    return null;
  }
}

// A refusal carries a code the page translates, the same thing in English,
// and whatever values the translation needs. A change to a station is
// refused with the station's errors instead, each with the field it is about.
export type Refused = {
  ok: false;
  status: number;
  code: string | null;
  message: string;
  values: Record<string, string | number>;
  errors: Problem[];
};

export type Outcome<T = unknown> = { ok: true; data: T } | Refused;

// The other half of the session (SessionProof on the server): the browser
// sends the cookie to every port of this host, but only this page's origin
// reads its storage. One for all the tabs, as the cookie is; a browser that
// refuses the storage keeps it for this tab alone.
const proofHeader = "X-DataRelay-Session";
const proofKey = "datarelay.session";
let tabProof = "";

function sessionProof(): string {
  try {
    return localStorage.getItem(proofKey) ?? tabProof;
  } catch {
    return tabProof;
  }
}

function keepProof(proof: string) {
  tabProof = proof;
  try {
    localStorage.setItem(proofKey, proof);
  } catch {
    // Kept for this tab.
  }
}

// The proof goes with the session: the other tabs, which hear of it, look at
// who is signed in again.
export async function signOut(): Promise<Outcome> {
  const outcome = await send("/api/access/sign-out");
  if (outcome.ok) {
    tabProof = "";
    try {
      localStorage.removeItem(proofKey);
    } catch {
      // Kept for this tab alone, which has just dropped it.
    }
  }
  return outcome;
}

const refusals = new EventTarget();
const unauthorized = "unauthorized";

// Calls back when the session may have ended or changed: a call refused for
// want of one, or another tab that signed out or in. Returns what stops it.
export function onSessionChange(changed: () => void): () => void {
  const stored = (event: StorageEvent) => {
    // No key is a storage emptied whole.
    if (event.key === proofKey || event.key === null) {
      changed();
    }
  };
  refusals.addEventListener(unauthorized, changed);
  window.addEventListener("storage", stored);
  return () => {
    refusals.removeEventListener(unauthorized, changed);
    window.removeEventListener("storage", stored);
  };
}

// The headers every call to the API carries; without the first the server
// refuses, so a page of another site, or of another port of this host, can
// neither read nor change anything with the person's session. The proof is
// read again at each call: signing in again gives another.
export const studioHeader = {
  "X-DataRelay": "1",
  get [proofHeader]() {
    return sessionProof();
  },
};

// fetch() with the studio's header: the one way the page calls the API, but
// for a controller's script, which import() loads.
export async function studioFetch(path: string, init: Omit<RequestInit, "headers"> & { headers?: Record<string, string> } = {}): Promise<Response> {
  const response = await fetch(path, { ...init, headers: { ...studioHeader, ...init.headers } });
  const proof = response.headers.get(proofHeader);
  if (proof !== null) {
    keepProof(proof);
  }
  if (response.status === 401) {
    refusals.dispatchEvent(new Event(unauthorized));
  }
  return response;
}

export function unreachable(error: unknown): Refused {
  return { ok: false, status: 0, code: "network.unreachable", message: String(error), values: {}, errors: [] };
}

// Never throws. A server that does not answer at all - the service
// restarting, the network down - comes back as a refusal like any other,
// so whoever waits on it can say so and let the person try again.
export async function send<T = unknown>(path: string, body?: unknown, method = "POST", headers: Record<string, string> = {}): Promise<Outcome<T>> {
  let response: Response;
  let text: string;
  try {
    response = await studioFetch(path, {
      method,
      headers: body === undefined ? headers : { ...headers, "Content-Type": "application/json" },
      body: body === undefined ? undefined : JSON.stringify(body),
    });
    text = await response.text();
  } catch (error) {
    return unreachable(error);
  }

  if (response.ok) {
    return { ok: true, data: (text === "" ? undefined : JSON.parse(text)) as T };
  }
  return refusalOf(response.status, text);
}

// What the server said when it refused, for any request that went through
// send()'s header but expects something other than JSON back.
export function refusalOf(status: number, text: string): Refused {
  try {
    const refusal = JSON.parse(text) as {
      code?: string;
      message?: string;
      values?: Record<string, string | number>;
      errors?: Problem[];
    };
    const values = refusal.values ?? {};

    // A refusal that says how long to wait also gets the moment the wait
    // ends, so the page can count down to it however long it stays open.
    if (typeof values.seconds === "number") {
      values.until = Date.now() + values.seconds * 1000;
    }
    return { ok: false, status, code: refusal.code ?? null, message: refusal.message ?? text, values, errors: refusal.errors ?? [] };
  } catch {
    // Not JSON: the text is the message.
    return { ok: false, status, code: null, message: text, values: {}, errors: [] };
  }
}

// The shortest password the server takes for an account (UserStore.MinPasswordLength).
export const MinPasswordLength = 12;
