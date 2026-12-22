import { expect, test } from "vitest";
import { bootDone, bootStart, bootStep, holdSteps, markPlaces, markText, noiseSteps, type BootMark } from "./booting";

const run = (mark: BootMark, steps: number, answered: boolean) => {
  for (let step = 0; step < steps; step++) {
    mark = bootStep(mark, answered);
  }
  return mark;
};

const shown = (mark: BootMark) =>
  markPlaces(mark, () => 0)
    .map((place) => (place.kind === "noise" ? "·" : place.glyph))
    .join("");

// Nothing is spelt while the studio has not answered, however long that
// lasts. Risk: a name that says the page is ready when nothing has answered.
test("the mark stays noise while the studio has not answered", () => {
  const mark = run(bootStart, 200, false);
  expect([mark.spelt, shown(mark)]).toEqual([0, "··········"]);
});

// A studio that answers at once still gets the noise's first steps, then the
// letters left to right and the slash last, then the whole mark held before
// it is done. Risk: a mark cut short on a local network, where the answer
// comes before the first frame.
test("an answer at once still plays the whole mark, the slash last", () => {
  let mark = run(bootStart, noiseSteps, true);
  expect(mark.spelt).toBe(0);
  mark = run(mark, 4, true);
  expect(shown(mark)).toBe("DATA······");
  mark = run(mark, 5, true);
  expect(shown(mark)).toBe("DATA·RELAY");
  mark = run(mark, 1, true);
  expect(shown(mark)).toBe(markText);
  expect(markPlaces(mark, () => 0)[4].kind).toBe("slash");
  mark = run(mark, holdSteps - 1, true);
  expect(bootDone(mark)).toBe(false);
  expect(bootDone(run(mark, 1, true))).toBe(true);
});

// A studio that answers after a long wait has had its noise: the letters
// start at once. Risk: a slow studio that adds the noise's time again.
test("a late answer spells at once", () => {
  const mark = run(run(bootStart, 50, false), 1, true);
  expect(mark.spelt).toBe(1);
});

// The noise never shows a slash: the mark's slash only ever arrives as
// itself. Risk: the acid slash lost among slashes of noise.
test("the noise has no slash", () => {
  const glyphs = Array.from({ length: 100 }, (_, index) => markPlaces(bootStart, () => index / 100)[0].glyph);
  expect(glyphs).not.toContain("/");
});
