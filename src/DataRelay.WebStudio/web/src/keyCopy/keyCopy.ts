import { read, refusalOf, studioFetch, unreachable, type Outcome } from "../access";

// KeyCopyStatus on the server.
export type KeyCopyStatus = {
  lastCopy: string | null;
  copyDue: boolean;
  computer: string;
};

export type Download = { file: Blob; name: string };

// As KeyCopyEndpoints.MaxBodyBytes allows once the file is in base64, with
// room for the password and the code: a larger file is no copy DataRelay
// wrote, and is refused here rather than sent.
export const maxFileBytes = 2 * 1024;

export function readKeyCopy(): Promise<KeyCopyStatus | null> {
  return read<KeyCopyStatus>("/api/key-copy");
}

// The file comes back as a download, not JSON, so it is read here with the
// same header and the same refusals send() gives.
export async function downloadCopy(path: string, body: Record<string, string>, fallbackName?: string): Promise<Outcome<Download>> {
  try {
    const response = await studioFetch(path, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify(body),
    });
    if (!response.ok) {
      return refusalOf(response.status, await response.text());
    }
    return { ok: true, data: { file: await response.blob(), name: downloadName(response.headers.get("Content-Disposition"), fallbackName) } };
  } catch (error) {
    return unreachable(error);
  }
}

export function exportKeyCopy(password: string, ownPassword: string): Promise<Outcome<Download>> {
  return downloadCopy("/api/key-copy/export", { password, ownPassword });
}

// The name the server gave the file, which carries the computer's name and
// the day; the encoded form first, as browsers read it.
export function downloadName(disposition: string | null, fallback = "DataRelay.drkey"): string {
  const encoded = /filename\*=UTF-8''([^;]+)/i.exec(disposition ?? "")?.[1];
  if (encoded !== undefined) {
    try {
      return decodeURIComponent(encoded);
    } catch {
      // Falls back to the plain name.
    }
  }
  return /filename="?([^";]+)"?/i.exec(disposition ?? "")?.[1] ?? fallback;
}

// A file's bytes in base64, as a restore asks for them.
export function base64(bytes: Uint8Array): string {
  let text = "";
  for (const byte of bytes) {
    text += String.fromCharCode(byte);
  }
  return btoa(text);
}
