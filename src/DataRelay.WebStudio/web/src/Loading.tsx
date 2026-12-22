import type { ReactNode } from "react";
import { StatusMark } from "./StatusMark";

// What is not there yet, said the same way wherever the page waits: the hollow square of
// something not running, and the words in mono. A status, so a screen reader hears it once.
export function Loading({ children }: { children: ReactNode }) {
  return (
    <p role="status" className="flex items-center gap-2 font-mono text-label text-text-muted">
      <StatusMark shape="hollow" className="text-text-dim" />
      {children}
    </p>
  );
}
