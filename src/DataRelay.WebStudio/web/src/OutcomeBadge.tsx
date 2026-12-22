import type { RunOutcome } from "./engine";
import { useI18n } from "./i18n";
import type { Key } from "./i18n/en";
import { StatusMark } from "./StatusMark";

// A shape for each outcome as well as a colour. A success is quiet, as a
// connected station is: only what is under way, replaced or failed is coloured.
// No plate: it stands in its own column of the transactions' ledger.
const outcomeMarks = {
  None: { shape: "hollow", colour: "text-text-dim" },
  Running: { shape: "half", colour: "text-cyan" },
  Succeeded: { shape: "filled", colour: "text-acid" },
  Failed: { shape: "diamond", colour: "text-hot" },
  Superseded: { shape: "warn", colour: "text-warn" },
} as const satisfies Record<RunOutcome, object>;

const outcomeTexts: Record<RunOutcome, Key> = {
  None: "outcome.None",
  Running: "outcome.Running",
  Succeeded: "outcome.Succeeded",
  Failed: "outcome.Failed",
  Superseded: "outcome.Superseded",
};

export function OutcomeBadge({ outcome }: { outcome: RunOutcome }) {
  const { t } = useI18n();
  const { shape, colour } = outcomeMarks[outcome];
  const quiet = outcome === "Succeeded" || outcome === "None";

  return (
    <span className={`inline-flex items-center gap-1.5 font-mono text-label uppercase ${quiet ? "text-text-muted" : colour}`}>
      <StatusMark shape={shape} className={colour} />
      {t(outcomeTexts[outcome])}
    </span>
  );
}
