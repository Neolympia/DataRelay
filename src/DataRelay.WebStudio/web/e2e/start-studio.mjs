// Starts the real studio, as built by `dotnet build -c Release`, on a fresh
// installation: an empty data folder, so the first account is still to be
// created, and the demo stations' files beside it, for the terminal to import
// once that account is made (first-account.spec.ts), so the page has
// something to show.
// The browser tests run against this process; nothing in it is a fake.

import { spawn } from "node:child_process";
import { randomBytes } from "node:crypto";
import { cpSync, mkdirSync, rmSync, writeFileSync } from "node:fs";
import { join } from "node:path";
import { fileURLToPath } from "node:url";
import { binary, credentials, environment, incoming, root } from "./installation.mjs";

const repository = fileURLToPath(new URL("../../../..", import.meta.url));

rmSync(root, { recursive: true, force: true });
cpSync(join(repository, "samples/demo"), incoming, { recursive: true });

// The key that protects the data key, as systemd or a container would hand
// it over; Windows protects it with DPAPI and does not look here.
mkdirSync(credentials, { recursive: true });
writeFileSync(join(credentials, "datarelay-key-protector"), randomBytes(32));

const studio = spawn("dotnet", [binary], { stdio: "inherit", env: environment });

process.on("SIGINT", () => studio.kill());
process.on("SIGTERM", () => studio.kill());
studio.on("error", (error) => {
  console.error(`The studio could not start: ${error.message}`);
  process.exit(1);
});
// A studio stopped by a signal has no exit code, and its end is a failure.
studio.on("exit", (code) => process.exit(code ?? 1));
