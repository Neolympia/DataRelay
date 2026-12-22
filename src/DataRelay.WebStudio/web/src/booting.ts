import { glyphs } from "./search/decoding";

// The mark shown while the studio is first asked who is there: the product's
// name runs as noise, then is spelt with the slash last. Kept apart from the
// page so it can be tested without a clock.
export const markText = "DATA/RELAY";

const slash = markText.indexOf("/");

// The letters left to right, then the slash: the mark ends on the relay's
// point, in acid.
const spellOrder = Array.from(markText, (_, place) => place)
  .filter((place) => place !== slash)
  .concat(slash);

// The slash only ever arrives as itself, never as noise.
const noiseGlyphs = glyphs.replace("/", "");

// Steps of noise before the first letter, however soon the studio answers:
// the whole mark always plays.
export const noiseSteps = 4;

// How long the whole mark stays, in steps.
export const holdSteps = 5;

export type BootMark = { steps: number; spelt: number; held: number };

export type MarkPlace = { glyph: string; kind: "noise" | "letter" | "slash" };

export const bootStart: BootMark = { steps: 0, spelt: 0, held: 0 };

// One step: noise until the studio has answered and the noise has run long
// enough, then one more place spelt, then the whole mark held.
export function bootStep(mark: BootMark, answered: boolean): BootMark {
  if (!answered || mark.steps < noiseSteps) {
    return { ...mark, steps: mark.steps + 1 };
  }
  if (mark.spelt < markText.length) {
    return { ...mark, spelt: mark.spelt + 1 };
  }
  return { ...mark, held: Math.min(mark.held + 1, holdSteps) };
}

export const bootDone = (mark: BootMark) => mark.spelt === markText.length && mark.held === holdSteps;

// What each place shows: random gives a number from 0 up to 1, as Math.random.
export function markPlaces(mark: BootMark, random: () => number): MarkPlace[] {
  const spelt = new Set(spellOrder.slice(0, mark.spelt));
  return [...markText].map((glyph, place) =>
    spelt.has(place) ? { glyph, kind: place === slash ? "slash" : "letter" } : { glyph: noiseGlyphs[Math.floor(random() * noiseGlyphs.length)], kind: "noise" },
  );
}
