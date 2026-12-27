// Whether a refusal asks for the one-time code of the log: from another
// computer, or from this one too when the installation has stations but its
// accounts are missing.
export function asksForCode(code: string | null): boolean {
  return code === "access.setupNeedsCode" || code === "access.setupAccountsMissing";
}

// What the first account's form sends. The data key goes under the account's
// password only when it was offered and the person chose to; otherwise the
// field is left out and the key stays opened by DataRelay itself.
export function setupBody(fields: { name: string; password: string; code: string; language: string }, offered: boolean, askPassword: boolean) {
  return {
    name: fields.name,
    password: fields.password,
    code: fields.code || undefined,
    language: fields.language,
    keyPasswords: offered && askPassword ? true : undefined,
  };
}
