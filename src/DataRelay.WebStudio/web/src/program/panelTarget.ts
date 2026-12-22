import type { Translate } from "../i18n";
import { appendedTo, withLength } from "./browse";
import { withStep } from "./edit";
import type { Program } from "./model";
import { blockTexts, stepSummary } from "./outline";
import type { Target } from "./PlcPanel";

// The block a "+" of the panel appends to: the READ or WRITE opened last
// that is still open. A set keeps the order its members went in, and opening
// a step adds it last, so the last such step in the set is the one. It takes
// as many tags as the transaction has room for.
export function panelTarget(program: Program, room: number, open: ReadonlySet<number>, onChange: (program: Program) => void, t: Translate): Target | null {
  const steps = program.steps ?? [];
  const index = [...open].filter((at) => steps[at] !== undefined && appendedTo(steps[at], [], 0) !== null).at(-1);
  if (index === undefined) {
    return null;
  }
  const summary = stepSummary(steps[index]);
  const name = "name" in summary ? summary.name : null;
  return {
    label: `${t(blockTexts[summary.kind])} ${name ?? `#${index + 1}`}`,
    receive: (leaves) => {
      const appended = appendedTo(steps[index], leaves, room);
      if (appended === null) {
        return { added: 0, present: 0, cut: false };
      }
      const { step, ...added } = appended;
      onChange(withStep(program, index, step));
      return added;
    },
    fill: (address, maxLength) => {
      const filled = withLength(steps[index], address, maxLength);
      if (filled === null || filled.filled === 0) {
        return 0;
      }
      onChange(withStep(program, index, filled.step));
      return filled.filled;
    },
  };
}
