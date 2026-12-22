import { useId, type ReactNode } from "react";

// The wide column takes what the table has to spare; the others stay as wide as
// their contents, so the facts of a row stand together.
type LedgerHead = { label: string; numeric?: boolean; wide?: boolean };

type Props = {
  title: string;
  count: number;
  // A sentence under the title, for a list whose purpose is not plain from its name.
  intro?: string;
  // Said in place of the table while there is no row, so no column names stand over nothing.
  empty?: ReactNode;
  heads: LedgerHead[];
  children: ReactNode;
};

// A list of like things read across: rows of at least 44px between rule lines, the
// facts in columns, no plate. Below the extra-large breakpoint, where seven columns no
// longer fit, each row folds into lines of its own and the column names go: each figure
// then carries its own word.
export function Ledger({ title, count, intro, empty, heads, children }: Props) {
  const id = useId();

  return (
    <section aria-labelledby={id} className="space-y-3">
      <ListTitle id={id} title={title} count={count} />
      {intro !== undefined && <p className="max-w-[65ch] text-small text-text-muted">{intro}</p>}
      {count === 0 && empty !== undefined ? (
        <div className="border-t border-line pt-3">{empty}</div>
      ) : (
        <table aria-labelledby={id} className="w-full border-collapse text-left max-xl:block">
          <thead className="max-xl:hidden">
            <tr className="border-b border-line">
              {heads.map((head) => (
                <th
                  key={head.label}
                  scope="col"
                  className={`px-3 pb-2 align-bottom text-label font-medium uppercase text-text-dim ${head.numeric ? "text-right" : ""} ${head.wide ? "w-full" : "whitespace-nowrap"}`}
                >
                  {head.label}
                </th>
              ))}
            </tr>
          </thead>
          <tbody className="max-xl:block">{children}</tbody>
        </table>
      )}
    </section>
  );
}

// The title of a list, a ledger's or that of a list of tiles on the same page, with how
// many it holds in mono beside it; the count follows the title's last word, also where
// the title wraps. A list not read yet has no count: zero would say it is empty.
export function ListTitle({ id, title, count }: { id: string; title: string; count: number | null }) {
  return (
    <h3 id={id} className="font-display text-section-title font-bold uppercase text-text">
      {title}
      {count !== null && <span className="ml-3 font-mono text-small font-normal text-text-dim">{count}</span>}
    </h3>
  );
}

// The look of a ledger's row and cells, which fold below the extra-large breakpoint.
export const ledgerRow =
  "relative border-b border-line align-top transition-colors hover:bg-plate max-xl:flex max-xl:flex-wrap max-xl:items-baseline max-xl:gap-x-4 max-xl:gap-y-1 max-xl:py-3";
export const ledgerCell = "px-3 py-3 max-xl:p-0";
export const ledgerNumber = `${ledgerCell} whitespace-nowrap text-right font-mono text-label tabular-nums max-xl:text-left`;
