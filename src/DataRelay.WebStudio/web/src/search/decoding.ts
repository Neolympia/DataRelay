// The name that deciphers itself while a search runs: noise while addresses
// are tried, then each device found letter by letter, held a moment before
// the next. Kept apart from the page so it can be tested without a clock.
export type Named = { key: string; name: string };

export type Decoding = { seen: string[]; letters: number; held: number; noise: string };

export const glyphs = "ABCDEFGHKLMNPRSTUVXZ0123456789/#%&-";
const noiseLength = 10;
const noiseAhead = 6;

// How long a whole name stays, in steps.
export const holdSteps = 14;

export const startDecoding = (seen: Named[]): Decoding => ({ seen: seen.map((each) => each.key), letters: 0, held: 0, noise: "" });

export const currentName = (decoding: Decoding, found: Named[]): Named | null => found.find((each) => !decoding.seen.includes(each.key)) ?? null;

// One step: random gives a number from 0 up to 1, as Math.random.
export function decodeStep(decoding: Decoding, found: Named[], random: () => number): Decoding {
  const noise = (length: number) => Array.from({ length }, () => glyphs[Math.floor(random() * glyphs.length)]).join("");
  const current = currentName(decoding, found);
  if (current === null) {
    return { ...decoding, letters: 0, held: 0, noise: noise(noiseLength) };
  }
  if (decoding.letters < current.name.length) {
    const letters = decoding.letters + 1;
    return { ...decoding, letters, noise: noise(Math.min(noiseAhead, current.name.length - letters)) };
  }
  return decoding.held < holdSteps
    ? { ...decoding, held: decoding.held + 1, noise: "" }
    : { seen: [...decoding.seen, current.key], letters: 0, held: 0, noise: "" };
}
