import type { ReactNode } from "react";
import { StatusMark } from "./StatusMark";

// The last way out on a rail, such as starting over, reads quieter than the steps before it.
export const quietHeading = "font-display text-section-title font-bold uppercase text-text-muted";
// A heading inside such a step, under its own: a label, so the step keeps one title.
export const quietSubheading = "font-mono text-label uppercase text-text-muted";

// The steps a screen offers when DataRelay is stopped, on one rail, in the order they are
// worth trying.
export function StepRail({ children }: { children: ReactNode }) {
  return <ol className="border-l border-line">{children}</ol>;
}

// One step on the rail: the sign is acid on the step the screen offers first, hollow on the others.
export function Step({ lead = false, children }: { lead?: boolean; children: ReactNode }) {
  return (
    <li className="relative space-y-3 pb-10 pl-7 last:pb-0">
      <StatusMark shape={lead ? "filled" : "hollow"} className={`absolute -left-1.5 top-2 bg-ground ${lead ? "text-acid" : "text-text-dim"}`} />
      {children}
    </li>
  );
}
