import { expect, test } from "vitest";
import { currentName, decodeStep, holdSteps, startDecoding, type Named } from "./decoding";

const found: Named[] = [
  { key: "a", name: "CPU" },
  { key: "b", name: "" },
];

// Each device found is deciphered a letter a step, held whole, then left for
// the next one, and noise alone runs when none is left; one with no name
// stops nothing. Risk: a name that never shows whole, or a device that
// blocks those after it.
test("names are deciphered one after the other", () => {
  let decoding = startDecoding([]);
  for (let letters = 1; letters <= 3; letters++) {
    decoding = decodeStep(decoding, found, () => 0);
    expect([decoding.letters, decoding.noise.length]).toEqual([letters, 3 - letters]);
  }
  for (let step = 0; step < holdSteps; step++) {
    decoding = decodeStep(decoding, found, () => 0);
    expect(currentName(decoding, found)?.key).toBe("a");
  }
  decoding = decodeStep(decoding, found, () => 0);
  expect(currentName(decoding, found)?.key).toBe("b");
  for (let step = 0; step <= holdSteps; step++) {
    decoding = decodeStep(decoding, found, () => 0);
  }
  expect(currentName(decoding, found)).toBeNull();
  expect(decodeStep(decoding, found, () => 0.999).noise).toHaveLength(10);
});

// Devices already there when the window opens are not deciphered. Risk: old
// results played again as if just found.
test("what was seen at the start is not deciphered", () => {
  expect(currentName(startDecoding(found), found)).toBeNull();
});
