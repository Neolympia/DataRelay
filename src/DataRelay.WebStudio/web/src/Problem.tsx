import type { ReactNode } from "react";

// DESIGN.md's look of a failure: hot pink text, bar and diamond, never a field.
const look = "message message-problem text-small text-hot";

// A failure the page reports. An alert, so a screen reader says it the moment
// it appears, wherever the reader is: a refusal must never sit silent below
// the button somebody pressed.
export function Problem({ id, className = "", children }: { id?: string; className?: string; children: ReactNode }) {
  return (
    <div id={id} role="alert" className={`${look} ${className}`}>
      {children}
    </div>
  );
}
