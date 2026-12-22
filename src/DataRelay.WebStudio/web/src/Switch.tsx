import type { ReactNode } from "react";

type Props = { on: boolean; onChange: (on: boolean) => void; id?: string; children: ReactNode };

// A switch: a square track that fills acid when on, and its name beside it,
// which is what a screen reader reads with its state.
export function Switch({ on, onChange, id, children }: Props) {
  return (
    <button
      type="button"
      role="switch"
      aria-checked={on}
      className="group inline-flex min-h-11 items-center gap-3 disabled:opacity-40"
      onClick={() => onChange(!on)}
    >
      <span
        aria-hidden="true"
        className={`flex h-6 w-11 items-center border p-0.5 transition-colors ${on ? "justify-end border-acid bg-acid" : "justify-start border-line bg-ground group-enabled:group-hover:border-line-strong"}`}
      >
        <span className={`h-4 w-4 ${on ? "bg-on-bright" : "bg-text-dim"}`} />
      </span>
      <span id={id} className={`font-display text-block-title font-bold uppercase ${on ? "text-acid" : "text-text"}`}>
        {children}
      </span>
    </button>
  );
}
