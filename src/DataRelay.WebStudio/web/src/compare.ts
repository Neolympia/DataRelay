// One field that differs between two texts of a station, each side's value as
// JSON; null is a side that lacks the field.
export type Compared = { path: string; before: string | null; after: string | null };

// One line of a value shown beside the other side's, and whether the other side has it.
export type Line = { text: string; changed: boolean };

// The lines of two values set side by side: those both have, in the order both
// have them, are the same; every other line is a change. A longest common
// subsequence over lines, few enough in a station's field for the square table.
export function lineDiff(before: string[], after: string[]): { before: Line[]; after: Line[] } {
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

// A value that is an object or a list, indented a key to a line, so it breaks between
// keys rather than in the middle of a word; a single value stays as it came.
export function indented(json: string): string | null {
  try {
    const value: unknown = JSON.parse(json);
    return typeof value === "object" && value !== null ? JSON.stringify(value, null, 2) : null;
  } catch {
    return null;
  }
}
