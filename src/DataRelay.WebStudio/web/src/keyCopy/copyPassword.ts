import type { Key } from "../i18n/en";
import common from "./commonPasswords.json";

// The rules of the password that protects a key copy, or a snapshot when its
// maker gives one. The server decides with the same rules
// (KeyCopy/CopyPassword.cs); here they are shown while the password is typed,
// so it never travels before it can pass. passwordCases.json holds the cases
// both sides are tested on.
//
// A file under a password is attacked offline, with no lock after wrong
// attempts, so the rules are the strictest of the sources read: NIST SP 800-63B-4 for the
// length, every character allowed and the list of common passwords; the DISA
// STIG for the four classes and at most three equal characters in a row.

export type PasswordProblem =
  "malformed" | "tooShort" | "tooLong" | "noUppercase" | "noLowercase" | "noDigit" | "noOther" | "repeated" | "common" | "contextWord";

// The rule each problem breaks, as its text says it.
export const passwordRuleTexts: Record<PasswordProblem, Key> = {
  malformed: "copyPassword.rule.malformed",
  tooShort: "copyPassword.rule.tooShort",
  tooLong: "copyPassword.rule.tooLong",
  noUppercase: "copyPassword.rule.noUppercase",
  noLowercase: "copyPassword.rule.noLowercase",
  noDigit: "copyPassword.rule.noDigit",
  noOther: "copyPassword.rule.noOther",
  repeated: "copyPassword.rule.repeated",
  common: "copyPassword.rule.common",
  contextWord: "copyPassword.rule.contextWord",
};

export const copyPasswordLimits = { min: 15, max: 128, maxRepeat: 3 } as const;

// A word of the context shorter than this is not looked for: a one-letter
// account name would forbid nearly every password. Windows skips account
// names shorter than three characters in its complexity rule for the same
// reason.
const minContextWord = 3;

const product = "DataRelay";

const commonPasswords = new Set(common.entries.map((entry) => entry.toLowerCase()));

// Every rule the password breaks, in a fixed order, so the page can tick each
// one off as it is met. The context is the words a guesser tries first beside
// the product's name: the exporting account's name and the computer's name.
export function copyPasswordProblems(password: string, context: readonly string[]): PasswordProblem[] {
  // A lone surrogate is no character at all, and cannot be normalized the
  // same way on both sides.
  if (/\p{Cs}/u.test(password)) {
    return ["malformed"];
  }

  // The same password typed on another keyboard may come in another Unicode
  // form; the file is encrypted under NFC, so the rules count NFC too.
  const normalized = password.normalize("NFC");
  const characters = [...normalized];
  const problems: PasswordProblem[] = [];

  if (characters.length < copyPasswordLimits.min) problems.push("tooShort");
  if (characters.length > copyPasswordLimits.max) problems.push("tooLong");
  if (!/\p{Lu}/u.test(normalized)) problems.push("noUppercase");
  if (!/\p{Ll}/u.test(normalized)) problems.push("noLowercase");
  if (!/\p{Nd}/u.test(normalized)) problems.push("noDigit");
  if (!/[^\p{Lu}\p{Ll}\p{Nd}]/u.test(normalized)) problems.push("noOther");
  if (longestRun(characters) > copyPasswordLimits.maxRepeat) problems.push("repeated");

  const lower = normalized.toLowerCase();
  if (commonPasswords.has(lower)) problems.push("common");

  const words = [product, ...context].map((word) => word.trim().normalize("NFC")).filter((word) => [...word].length >= minContextWord);
  if (words.some((word) => lower.includes(word.toLowerCase()))) problems.push("contextWord");

  return problems;
}

function longestRun(characters: readonly string[]): number {
  let longest = 0;
  let run = 0;
  for (let i = 0; i < characters.length; i++) {
    run = i > 0 && characters[i] === characters[i - 1] ? run + 1 : 1;
    longest = Math.max(longest, run);
  }
  return longest;
}
