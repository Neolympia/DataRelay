// The browser tests' installation, shared by e2e/start-studio.mjs, which
// starts the studio on it, and by the tests that put files where the engine
// would. Plain JavaScript, so the tests' type check needs no Node types.

import { spawnSync } from "node:child_process";
import { createCipheriv, createDecipheriv, randomBytes } from "node:crypto";
import { closeSync, copyFileSync, mkdirSync, openSync, readdirSync, readFileSync, writeFileSync, writeSync } from "node:fs";
import { tmpdir } from "node:os";
import { basename, join } from "node:path";
import { fileURLToPath } from "node:url";

// One fixed folder, emptied at every start: Playwright stops the studio by
// force, on Windows without a signal, so cleaning up at exit cannot be relied
// on, and a folder per run would pile up.
export const root = join(tmpdir(), "datarelay-browser");

// The program as built by `dotnet build -c Release`.
export const binary = fileURLToPath(new URL("../../bin/Release/net11.0/DataRelay.dll", import.meta.url));

// Where start-studio.mjs puts the demo stations' files, for the terminal to
// import into the running studio.
export const incoming = join(root, "incoming");

// The station files still waiting in the folder to import.
export function stationFiles() {
  return readdirSync(incoming).filter((file) => file.endsWith(".json"));
}

// Where OPC UA keeps its certificates: its folder among the protocols'.
const opcUaFolder = join(root, "data", "protocols", "opcUa");

// A self-signed PLC certificate made for these tests, valid until 2126, put
// in rejected/ as the engine leaves one whose PLC it refused.
export const plcThumbprint = "0F159454DFEA5E574B0775B546064FB379AD688A";

export function parkPlcCertificate() {
  const parked = join(opcUaFolder, "rejected", "certs");
  mkdirSync(parked, { recursive: true });
  copyFileSync(new URL("plc-certificate.der", import.meta.url), join(parked, `E2E Line PLC [${plcThumbprint}].der`));
}

// Alters a kept station by one byte, as damage or somebody with access to the
// folder would, so it no longer opens. On Windows the studio reading the
// file at that moment refuses the write: it is tried again for up to a
// second.
export function damageStation(id) {
  const file = join(root, "config", `${id}.sealed`);
  const content = readFileSync(file);
  content[content.length - 1] ^= 1;
  const until = Date.now() + 1000;
  for (;;) {
    try {
      writeFileSync(file, content);
      return;
    } catch (error) {
      if (!["EBUSY", "EPERM"].includes(error.code) || Date.now() > until) {
        throw error;
      }
      Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 20);
    }
  }
}

const audit = join(root, "data", "audit");

// Where start-studio.mjs hands the key over as systemd or a container would;
// Windows keeps its own with DPAPI in the data folder.
export const credentials = join(root, "credentials");

// The studio's environment, for the studio and for the terminal's commands,
// which find it by its data folder.
export const environment = {
  ...process.env,
  CREDENTIALS_DIRECTORY: credentials,
  // Development serves the page from the project's wwwroot, which the
  // page's build fills; the build of the binary has none beside it.
  ASPNETCORE_ENVIRONMENT: "Development",
  DATARELAY_DATA: join(root, "data"),
  DATARELAY_CONFIG: join(root, "config"),
};

// A terminal's command run as the account named, its password and then each
// answer piped in a line of their own; what it wrote and its exit code.
export function command(account, answers, ...args) {
  const run = spawnSync("dotnet", [binary, ...args, "--account", account.name], {
    input: [account.password, ...answers].join("\n") + "\n",
    encoding: "utf8",
    env: environment,
  });
  return { status: run.status, output: `${run.stdout}${run.stderr}` };
}

// Whether the studio under test protects its data key with a key handed
// over: everywhere but Windows, where DPAPI comes first.
const keyHandedOver = process.platform !== "win32";

// The data key, opened as the studio opens it: under the key handed over,
// sealed as HandedOverKeyKeeper seals it, or with DPAPI for this user on
// Windows, through PowerShell since Node has no binding for it.
function dataKey() {
  const keyFile = join(root, "data", "secrets", "data.key");
  if (keyHandedOver) {
    return openSealed(readFileSync(join(credentials, "datarelay-key-protector")), readFileSync(keyFile), Buffer.from("DataRelay data key", "utf8"));
  }

  const file = keyFile.replaceAll("'", "''");
  const script = `Add-Type -AssemblyName System.Security; [Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes('${file}'), [Text.Encoding]::UTF8.GetBytes('DataRelay data key'), 'CurrentUser'))`;
  const opened = spawnSync("powershell", ["-NoProfile", "-NonInteractive", "-Command", script], { encoding: "utf8" });
  if (opened.status !== 0) {
    throw new Error(`The data key would not open: ${opened.stderr}`);
  }
  return Buffer.from(opened.stdout.trim(), "base64");
}

// A sealed line is nonce, tag and text, AES-256-GCM, tied to its month as
// AuditFormat ties it.
function auditPurpose(file) {
  return Buffer.from(`DataRelay audit ${basename(file, ".sealed").toUpperCase()}`, "utf8");
}

// Whatever DataSeal seals: nonce, tag and text, AES-256-GCM, tied to its
// purpose.
function openSealed(key, content, purpose) {
  const decipher = createDecipheriv("aes-256-gcm", key, content.subarray(0, 12));
  decipher.setAAD(purpose);
  decipher.setAuthTag(content.subarray(12, 28));
  return Buffer.concat([decipher.update(content.subarray(28)), decipher.final()]);
}

function openLine(key, file, line) {
  return openSealed(key, Buffer.from(line, "base64"), auditPurpose(file)).toString("utf8");
}

function sealLine(key, file, text) {
  const nonce = randomBytes(12);
  const cipher = createCipheriv("aes-256-gcm", key, nonce);
  cipher.setAAD(auditPurpose(file));
  const sealed = Buffer.concat([cipher.update(text, "utf8"), cipher.final()]);
  return Buffer.concat([nonce, cipher.getAuthTag(), sealed]).toString("base64");
}

// Edits the newest entry of the audit log as somebody who can open the data
// key would, sealing it again, and gives back what puts it as it was, so the
// tests after this one find the chain whole. The line is overwritten where it
// stands, never the file rewritten: an entry the studio appends meanwhile
// would otherwise be lost, and the chain with it. That needs the edited text
// as long as the original, so the sealed line is too.
export function alterNewestAuditEntry(find, replace) {
  const newest = readdirSync(audit)
    .filter((name) => /^audit-\d{4}-\d{2}\.sealed$/.test(name))
    .sort()
    .at(-1);
  const file = join(audit, newest);
  const content = readFileSync(file, "latin1");
  // Every entry ends its line; base64 is ASCII, so characters are bytes.
  const end = content.length - 1;
  const at = content.lastIndexOf("\n", end - 1) + 1;
  const original = content.slice(at, end);
  const key = dataKey();
  const text = openLine(key, file, original);
  const edited = text.replace(find, replace);
  if (edited === text) {
    throw new Error(`The newest audit entry holds no ${find}: ${text}`);
  }
  if (Buffer.byteLength(edited) !== Buffer.byteLength(text)) {
    throw new Error(`${replace} is not as long as ${find}`);
  }
  writeAt(file, at, sealLine(key, file, edited));
  return () => writeAt(file, at, original);
}

// The studio holds the file shut to writers while it appends, which on
// Windows refuses an open for a moment: tried again for up to a second.
function writeAt(file, position, line) {
  for (let tries = 0; ; tries++) {
    try {
      const fd = openSync(file, "r+");
      try {
        writeSync(fd, line, position, "latin1");
      } finally {
        closeSync(fd);
      }
      return;
    } catch (error) {
      if (tries === 50 || (error.code !== "EBUSY" && error.code !== "EPERM")) {
        throw error;
      }
      Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 20);
    }
  }
}

// A file to hand a page's file input, holding text that is no file DataRelay
// wrote.
export function fileOf(name, text) {
  return { name, mimeType: "application/octet-stream", buffer: Buffer.from(text) };
}

// The PLC of the bench, as the engine's integration tests name it; null
// where there is none, and the tests that need it are skipped.
export const benchEndpoint = process.env.DATARELAY_TEST_OPCUA_ENDPOINT || null;
