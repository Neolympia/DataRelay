// One field that differs between two texts of a station, each side's value as
// JSON; null is a side that lacks the field.
export type Compared = { path: string; before: string | null; after: string | null };

// One line of a value shown beside the other side's, and whether the other side has it.
export type Line = { text: string; changed: boolean };

// The most cells of the table the lines are compared on: a thousand lines
// against as many, far past a station's field, take a moment.
const mostCells = 1_000_000;

// The lines of two values set side by side: those both have, in the order both
// have them, are the same; every other line is a change. A longest common
// subsequence over the lines between the start and the end both sides share.
// Past mostCells those are all a change: nobody reads so many one by one, and
// the text is somebody else's, who may make it as long as they like.
export function lineDiff(before: string[], after: string[]): { before: Line[]; after: Line[] } {
  const shorter = Math.min(before.length, after.length);
  let start = 0;
  while (start < shorter && before[start] === after[start]) {
    start++;
  }
  let end = 0;
  while (end < shorter - start && before[before.length - 1 - end] === after[after.length - 1 - end]) {
    end++;
  }
  const between = middleDiff(before.slice(start, before.length - end), after.slice(start, after.length - end));
  const same = (text: string) => ({ text, changed: false });
  const first = before.slice(0, start).map(same);
  const last = before.slice(before.length - end).map(same);
  return { before: [...first, ...between.before, ...last], after: [...first, ...between.after, ...last] };
}

function middleDiff(before: string[], after: string[]): { before: Line[]; after: Line[] } {
  if (before.length * after.length > mostCells) {
    const changed = (text: string) => ({ text, changed: true });
    return { before: before.map(changed), after: after.map(changed) };
  }
  const common = Array.from({ length: before.length + 1 }, () => new Array<number>(after.length + 1).fill(0));
  for (let i = before.length - 1; i >= 0; i--) {
    for (let j = after.length - 1; j >= 0; j--) {
      common[i][j] = before[i] === after[j] ? common[i + 1][j + 1] + 1 : Math.max(common[i + 1][j], common[i][j + 1]);
    }
  }
  const kept = { before: new Set<number>(), after: new Set<number>() };
  for (let i = 0, j = 0; i < before.length && j < after.length;) {
    if (before[i] === after[j]) {
      kept.before.add(i++);
      kept.after.add(j++);
    } else if (common[i + 1][j] >= common[i][j + 1]) {
      i++;
    } else {
      j++;
    }
  }
  return {
    before: before.map((text, at) => ({ text, changed: !kept.before.has(at) })),
    after: after.map((text, at) => ({ text, changed: !kept.after.has(at) })),
  };
}

// One line of a change told in one column: taken out, put in, or on both sides.
export type UnifiedLine = { text: string; side: "removed" | "added" | "same" };

// Two values in one column, line by line: where they part, what was taken out comes before
// what was put in its place.
export function unifiedLines(before: string[], after: string[]): UnifiedLine[] {
  const sides = lineDiff(before, after);
  const lines: UnifiedLine[] = [];
  let next = 0;
  const putIn = () => {
    for (; next < sides.after.length && sides.after[next].changed; next++) {
      lines.push({ text: sides.after[next].text, side: "added" });
    }
  };
  for (const { text, changed } of sides.before) {
    if (changed) {
      lines.push({ text, side: "removed" });
    } else {
      putIn();
      lines.push({ text, side: "same" });
      next++;
    }
  }
  putIn();
  return lines;
}

// A value of one line that changed: what was taken out and what was put in, between the
// start and the end that both sides share.
type InlineDiff = { start: string; removed: string; added: string; end: string };

const numeric = /^"?-?[\d.]+"?$/;

// The shared part is told apart only where it is at least half of the longer side: two words
// with a few letters in common are two words. A number changes whole, since 1500 that
// becomes 1600 is not a 5 that becomes a 6.
export function inlineDiff(before: string, after: string): InlineDiff {
  // Whole characters, so none written as two code units is ever cut in half.
  const was = Array.from(before);
  const is = Array.from(after);
  const shorter = Math.min(was.length, is.length);
  let start = 0;
  while (start < shorter && was[start] === is[start]) {
    start++;
  }
  let end = 0;
  while (end < shorter - start && was[was.length - 1 - end] === is[is.length - 1 - end]) {
    end++;
  }
  if (2 * (start + end) < Math.max(was.length, is.length) || (numeric.test(before) && numeric.test(after))) {
    return { start: "", removed: before, added: after, end: "" };
  }
  return {
    start: was.slice(0, start).join(""),
    removed: was.slice(start, was.length - end).join(""),
    added: is.slice(start, is.length - end).join(""),
    end: was.slice(was.length - end).join(""),
  };
}

// A character that is not seen, that turns the reading order round, or that is as blank as a
// space without being one, letters and a braille sign among them. A line's end and a tab lay
// a value out, and the wide space of Chinese and Japanese is told from a space by its width.
const unseen = /(?![\n\t \u{3000}])[\p{Cc}\p{Cf}\p{Default_Ignorable_Code_Point}\p{Z}\u{2800}]/gu;

// A value with the characters that are not seen written as their codes: two names that
// only differ by one would otherwise read the same to whoever approves or audits a change.
export function visible(value: string): string {
  return value.replace(unseen, escaped);
}

// A value that is an object or a list, indented a key to a line, so it breaks between
// keys rather than in the middle of a word; null for a single value, which stays on its
// line.
export function indented(json: string): string | null {
  try {
    const value: unknown = JSON.parse(json);
    return typeof value === "object" && value !== null ? visible(JSON.stringify(value, null, 2)) : null;
  } catch {
    return null;
  }
}

function escaped(character: string): string {
  return Array.from({ length: character.length }, (_, at) => `\\u${character.charCodeAt(at).toString(16).toUpperCase().padStart(4, "0")}`).join("");
}
