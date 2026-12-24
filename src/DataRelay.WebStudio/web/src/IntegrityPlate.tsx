import { auditProblemTexts, fileName, listedProblems, type AuditVerification } from "./audit";
import { copyLooks, sinceText, type AuditCopyView } from "./auditCopy/auditCopy";
import { useI18n } from "./i18n";
import { PlateCell } from "./PlateCell";
import { Button } from "./Button";
import { hint } from "./ui";

// What the page knows of the chain: being walked, the answer, or no answer.
export type Check = { state: "running" } | { state: "done"; result: AuditVerification } | { state: "failed" };

type Props = { check: Check; copy: AuditCopyView | null; onVerify: () => void; onCopySetUp: (() => void) | null };

// The two proofs that the log was not rewritten, side by side on one cut tile: the walk
// over the whole chain, and the copy of every entry on another computer, each in a mark,
// a word and its figures, so the auditor's first question is answered before the list.
// A broken chain draws the hazard band across the tile: the log itself no longer holds.
export function IntegrityPlate({ check, copy, onVerify, onCopySetUp }: Props) {
  const broken = check.state === "done" && !check.result.intact;

  return (
    <div className="tile tile-head bg-(--face)">
      {broken && <div className="hazard" aria-hidden="true" />}
      <div className="grid gap-6 p-4 sm:grid-cols-2 sm:gap-8 sm:p-6">
        <ChainHalf check={check} onVerify={onVerify} />
        {copy !== null && <CopyHalf copy={copy} onCopySetUp={onCopySetUp} />}
      </div>
    </div>
  );
}

// The answer of the walk over the whole chain, every problem by file and line.
function ChainHalf({ check, onVerify }: { check: Check; onVerify: () => void }) {
  const { t } = useI18n();
  const again = (
    <Button type="button" look="secondary" sign="again" disabled={check.state === "running"} onClick={onVerify}>
      {t("audit.verifyAgain")}
    </Button>
  );

  if (check.state === "running") {
    return (
      <PlateCell label={t("audit.chain")} shape="half" colour="text-text-muted" word={t("audit.chainChecking")} action={again}>
        <p className={hint}>{t("audit.verifying")}</p>
      </PlateCell>
    );
  }
  if (check.state === "failed") {
    return (
      <PlateCell label={t("audit.chain")} shape="diamond" colour="text-hot" word={t("audit.chainUnchecked")} action={again}>
        <p role="alert" className="text-small text-hot">
          {t("audit.verifyFailed")}
        </p>
      </PlateCell>
    );
  }

  const { result } = check;
  const range = { count: result.entries, first: result.first ?? 0, last: result.last ?? 0 };
  const origin = result.entries > 0 && !result.fromOrigin && <p className={hint}>{t("audit.notFromOrigin", { first: range.first })}</p>;
  if (result.intact) {
    return (
      <PlateCell label={t("audit.chain")} shape="filled" colour="text-acid" word={t("audit.chainIntactShort")} action={again}>
        <p className="text-small text-text">{result.entries === 0 ? t("audit.chainEmpty") : t("audit.chainIntact", range)}</p>
        {origin}
      </PlateCell>
    );
  }
  return (
    <PlateCell label={t("audit.chain")} shape="diamond" colour="text-hot" word={t("audit.chainBrokenShort")} action={again}>
      <div role="alert" className="space-y-2 text-small text-hot">
        <p className="font-medium">
          {result.problems.length < listedProblems
            ? t("audit.chainBroken", { count: result.problems.length })
            : t("audit.chainBrokenAtLeast", { count: listedProblems })}
        </p>
        <ul className="space-y-1">
          {result.problems.map((found) => (
            <li key={`${found.file}:${found.line}`} className="[overflow-wrap:anywhere]">
              <span className="font-mono text-label">{t("audit.problemAt", { file: fileName(found.file), line: found.line })}</span>{" "}
              {t(auditProblemTexts[found.kind])}
            </li>
          ))}
        </ul>
      </div>
      {origin}
    </PlateCell>
  );
}

// Whether the log is also held on another machine: without that copy the chain alone
// cannot show the log was not rewritten, so the auditor is told, and whoever may set the
// copy up is offered the way there.
function CopyHalf({ copy, onCopySetUp }: { copy: AuditCopyView; onCopySetUp: (() => void) | null }) {
  const { language, t } = useI18n();
  const { status } = copy;
  const look = copyLooks[status.state];
  const sentence =
    status.state === "Off"
      ? t("audit.copyOff")
      : status.state === "Lost"
        ? t("audit.copyLost", { when: sinceText(status, language) })
        : status.state === "Copying"
          ? t("audit.copyOn", { destination: `${copy.host ?? ""}:${copy.port ?? ""}`, sequence: status.copiedThrough })
          : t("auditCopy.state.Connecting");

  return (
    <PlateCell label={t("audit.copy")} shape={look.shape} colour={look.colour} word={t(look.word)}>
      <p className="text-small text-text-muted [overflow-wrap:anywhere]">{sentence}</p>
      {onCopySetUp !== null && (status.state === "Off" || status.state === "Lost") && (
        <button type="button" className="min-h-11 text-small font-medium text-acid underline underline-offset-4 hover:text-acid-raised" onClick={onCopySetUp}>
          {t("audit.copySetUp")}
        </button>
      )}
    </PlateCell>
  );
}
