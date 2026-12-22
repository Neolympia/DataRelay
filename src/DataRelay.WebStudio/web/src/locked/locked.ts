import { readAccess, refusalOf, type Access, type Refused } from "../access";

// How often the page asks while the locked server hands over to the studio.
export const StartingPollMs = 1000;

// The studio is up once the answer no longer says the key is locked. Only an
// answer counts: while the one server stops and the other starts, nothing
// answers, and that says nothing about which one will.
export function hasStarted(answer: Access | null): boolean {
  return answer !== null && answer.locked === undefined;
}

export async function readAccessIfAnswered(): Promise<Access | null> {
  try {
    return await readAccess();
  } catch {
    return null;
  }
}

// The wait the server is still holding the form shut for when the page loads,
// as the refusal the page would have been given by a wrong answer, so the
// same countdown counts it.
export function shutRefusal(seconds: number | null): Refused | null {
  return seconds === null ? null : refusalOf(429, JSON.stringify({ code: "unlock.shut", message: "", values: { seconds } }));
}
