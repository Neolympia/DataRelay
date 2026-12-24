import { useId, useState, type ReactNode } from "react";
import { ConfirmDialog } from "./ConfirmDialog";
import type { GlyphName } from "./Glyph";

export type Question = { title: string; consequence: string; confirm: string; sign: GlyphName; danger?: boolean };

// A question asked in a window before a change made on the page alone, such as a step
// taken out of a program: nothing is sent, so the answer is yes or no and nothing waits.
// The caller places the window, outside any form of its own, since the window is one.
export function useConfirm(): [ask: (question: Question, yes: () => void) => void, window: ReactNode] {
  const id = useId();
  const [asked, setAsked] = useState<{ question: Question; yes: () => void } | null>(null);
  const shown = asked && (
    <ConfirmDialog
      id={id}
      {...asked.question}
      busy={false}
      onClose={() => setAsked(null)}
      onConfirm={(event) => {
        event.preventDefault();
        setAsked(null);
        asked.yes();
      }}
    />
  );
  return [(question, yes) => setAsked({ question, yes }), shown];
}
