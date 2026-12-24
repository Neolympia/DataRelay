import { useState, type ReactNode } from "react";
import { Back } from "./Back";

type Props = {
  title: ReactNode;
  // A station not named yet shows its file's name, fainter, as its tile does.
  unnamed?: boolean;
  back?: { label: ReactNode; onBack: () => void };
  // Under the title: where the thing stands, in a mark and a sentence or two.
  status?: ReactNode;
  // At the right of the title, at most one of them primary.
  actions?: ReactNode;
  // An action kept away from the others, such as a stop: in the upper corner, across from
  // the title; on a phone, last.
  apart?: ReactNode;
  // Across the head under the title and status, such as a station's cause of failure.
  below?: ReactNode;
  intro?: ReactNode;
  // A thing with a living state draws its head as a cut tile, lit pink while it needs
  // somebody; every other page's head stands over a rule.
  tone?: "plain" | "tile" | "lit";
  children: ReactNode;
};

// The head of every page after sign-in but the stations' own: the way back, the title,
// how it stands and what may be done, on the top bar's edge. Smaller than the Display of
// the stations page and of the screens before sign-in, which are watched from beside the
// machine; these are read.
export function PageFrame({ title, unnamed = false, back, status, actions, apart, below, intro, tone = "plain", children }: Props) {
  const flood = useFlood(tone === "lit");
  const head =
    tone === "plain" ? "border-b border-line pb-5" : `tile tile-head p-5 sm:p-6 ${tone === "lit" ? "tile-lit" : "bg-(--face)"} ${flood ? "tile-flood" : ""}`;
  const heading = (
    <h2 className={`min-w-0 font-display text-page-title font-extrabold uppercase [overflow-wrap:anywhere] ${unnamed ? "opacity-70" : ""}`}>{title}</h2>
  );

  return (
    <div className="space-y-8">
      <div className="space-y-3">
        {back && <Back label={back.label} onBack={back.onBack} />}
        {/* Read in this order on a phone, why before what to do; from the small breakpoint
            the actions move up beside the title, and what is below spans the head. Actions
            that would leave the title less than its basis go on a row of their own under
            it, or it would break at every letter. */}
        <div className={`flex flex-col gap-x-8 gap-y-4 sm:flex-row sm:flex-wrap sm:items-end ${head}`}>
          {apart ? (
            <>
              <div className="flex w-full items-start justify-between gap-x-8 max-sm:contents">
                <div className="min-w-0 grow">{heading}</div>
                <div className="shrink-0 max-sm:order-last">{apart}</div>
              </div>
              <div className="-mt-2 min-w-0 sm:grow sm:basis-80">{status}</div>
            </>
          ) : (
            <div className="min-w-0 space-y-2 sm:grow sm:basis-80">
              {heading}
              {status}
            </div>
          )}
          {below !== undefined && <div className="space-y-4 sm:order-1 sm:w-full">{below}</div>}
          {intro !== undefined && (
            <div className="sm:order-1 sm:w-full">
              <p className={`max-w-[65ch] text-small ${tone === "lit" ? "" : "text-text-muted"}`}>{intro}</p>
            </div>
          )}
          {actions && <div className="flex flex-col items-stretch gap-2 sm:flex-row sm:flex-wrap sm:items-center">{actions}</div>}
        </div>
      </div>
      {children}
    </div>
  );
}

// The pink crosses the head only when the thing comes to need somebody while the page is
// open: entering a page already in trouble shows it lit at once, as news would not be.
function useFlood(lit: boolean) {
  const [seen, setSeen] = useState({ lit, flood: false });
  if (seen.lit !== lit) {
    setSeen({ lit, flood: lit });
  }
  return seen.flood;
}
