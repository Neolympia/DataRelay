import type { ComponentProps, ReactNode } from "react";
import { StatusMark } from "./StatusMark";

type Props = {
  label: string;
  shape: ComponentProps<typeof StatusMark>["shape"];
  colour: string;
  word: string;
  // Beside the word rather than under the sentence, so the tile stays short on a phone
  // and what follows starts in the first screen.
  action?: ReactNode;
  children: ReactNode;
};

// One cell of a tile that answers a page's first question, such as whether the audit log
// holds or whether the backup is done: its name as a heading in dim mono, then a mark and
// a word in Section title capitals, then its sentence and figures.
export function PlateCell({ label, shape, colour, word, action, children }: Props) {
  return (
    <div className="min-w-0 space-y-3">
      <h3 className="font-mono text-label uppercase text-text-dim">{label}</h3>
      <div className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2">
        <p className={`flex items-center gap-3 font-display text-section-title font-bold uppercase ${colour}`}>
          <StatusMark shape={shape} />
          {word}
        </p>
        {action}
      </div>
      {children}
    </div>
  );
}
