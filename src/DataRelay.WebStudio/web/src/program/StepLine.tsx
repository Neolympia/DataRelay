import type { ReactNode } from "react";
import { FieldName } from "../FieldName";
import { StatusMark } from "../StatusMark";
import type { Problem } from "../transactions";
import { useFinding } from "../useFinding";
import { Glyph, type GlyphName } from "../Glyph";

// The vertical line that joins the blocks into one run, where it begins and
// where it stops.
export const rail = {
  first: "before:bottom-0 before:top-[1.375rem]",
  through: "before:inset-y-0",
  last: "before:top-0 before:h-[1.375rem]",
};
export const railed = "relative grid grid-cols-[2rem_minmax(0,1fr)] gap-x-1 before:absolute before:left-[15.5px] before:w-px before:bg-line";

// On the ground, so the rail seems to pass behind the sign.
export function RailGlyph({ name, className }: { name: GlyphName; className: string }) {
  return (
    <span className="relative mt-[0.6875rem] justify-self-center self-start bg-ground py-0.5">
      <Glyph name={name} className={`h-[1.125rem] w-[1.125rem] ${className}`} />
    </span>
  );
}

// A line that opens: whether it is open, and what it shows when it is.
export type Form = { open: boolean; toggle: () => void; content: ReactNode };

// One line of the program on the rail: its block, what it says, what
// validation found about it, and its form when it opens.
export function Line({
  at,
  glyph,
  block,
  problems,
  warnings,
  field,
  form,
  tools,
  children,
}: {
  at: keyof typeof rail;
  glyph: GlyphName;
  block: string;
  problems: Problem[];
  warnings: Problem[];
  // A finding's field in words, from the line on.
  field: (path: string) => string;
  form: Form | undefined;
  // Buttons that act on the line, beside it rather than inside its own.
  tools: ReactNode;
  children: ReactNode;
}) {
  const explain = useFinding();
  const opened = form?.open === true;
  const row = "flex min-h-11 min-w-0 flex-1 flex-wrap items-baseline gap-x-3 px-2 py-2 text-left";
  const heading = (
    <>
      <span className="inline-flex min-w-36 shrink-0 items-center gap-2">
        {form === undefined ? (
          <span className="w-3 shrink-0" />
        ) : (
          <Glyph name={opened ? "down" : "closed"} className={`h-3 w-3 ${opened ? "text-acid" : "text-text-dim"}`} />
        )}
        <span className={`font-display text-block-title font-bold uppercase ${opened ? "text-acid" : "text-text"}`}>{block}</span>
      </span>
      <span className="min-w-0 break-words font-mono text-label text-text-muted">{children}</span>
    </>
  );
  return (
    <li className={`${railed} ${rail[at]}`}>
      <RailGlyph name={glyph} className={problems.length > 0 ? "text-hot" : opened ? "text-acid" : "text-text-muted"} />
      <div className={`min-w-0 ${at === "last" ? "" : "border-b border-line"}`}>
        <div className={`flex items-start ${form === undefined ? "" : "transition-colors hover:bg-plate"}`}>
          {form === undefined ? (
            <div className={row}>{heading}</div>
          ) : (
            <button type="button" aria-expanded={form.open} className={row} onClick={form.toggle}>
              {heading}
            </button>
          )}
          {tools && <span className="flex shrink-0">{tools}</span>}
        </div>
        {[
          ...problems.map((item) => ({ item, tone: "text-hot", shape: "diamond" as const })),
          ...warnings.map((item) => ({ item, tone: "text-warn", shape: "hollow" as const })),
        ].map(({ item, tone, shape }) => (
          <p key={`${tone}:${item.path}:${item.message}`} className={`mb-2 flex items-start gap-2 pl-2 text-label ${tone}`}>
            <StatusMark shape={shape} className="mt-0.5" />
            <span className="min-w-0">
              <FieldName text={field(item.path)} path={item.path} />
              {explain(item)}
            </span>
          </p>
        ))}
        {form?.open && <div className="px-2 pb-4 pt-1">{form.content}</div>}
      </div>
    </li>
  );
}
