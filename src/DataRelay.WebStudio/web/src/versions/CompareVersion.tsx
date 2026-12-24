import { useEffect, useId, useState } from "react";
import { CompareWindow, compareTitle } from "../CompareWindow";
import { Comparison } from "../Comparison";
import { useI18n } from "../i18n";
import type { Key } from "../i18n/en";
import { Loading } from "../Loading";
import { Problem } from "../Problem";
import { Button } from "../Button";
import { choice, hint } from "../ui";
import { compareVersion, type Beside, type ComparedVersion } from "./versions";

type Props = {
  station: string;
  number: number;
  // Null when the version cannot be gone back to from here: it already runs, or this
  // account does not change what runs.
  onGoBack: (() => void) | null;
  onClose: () => void;
};

const besides: Record<Beside, { name: Key; same: Key }> = {
  online: { name: "compare.online", same: "versions.sameAsRunning" },
  offline: { name: "compare.offline", same: "versions.sameAsFile" },
};

// One version beside what runs, or beside the file where there is one, so whoever goes
// back to it has first seen what that changes.
export function CompareVersion({ station, number, onGoBack, onClose }: Props) {
  const { t } = useI18n();
  const heading = useId();
  const [compared, setCompared] = useState<ComparedVersion | "reading" | "failed">("reading");
  const [chosen, setChosen] = useState<Beside | null>(null);

  useEffect(() => {
    let cancelled = false;
    void compareVersion(station, number).then((read) => {
      if (!cancelled) {
        setCompared(read ?? "failed");
      }
    });
    return () => {
      cancelled = true;
    };
  }, [station, number]);

  const read = typeof compared === "string" ? null : compared;
  const offered = (["online", "offline"] as const).filter((each) => read?.[each]);
  const beside = chosen ?? offered[0];
  const differences = read?.[beside] ?? null;
  const name = t("versions.name", { number });

  return (
    <CompareWindow
      title={name}
      count={differences?.length ?? null}
      onClose={onClose}
      answer={
        onGoBack && (
          <Button type="button" look="primary" sign="goBack" onClick={onGoBack}>
            {t("versions.goBack")}
          </Button>
        )
      }
    >
      {offered.length > 1 && (
        <div role="radiogroup" aria-labelledby={heading} className="flex flex-wrap items-center gap-x-3 gap-y-1">
          <span id={heading} className={hint}>
            {t("versions.compareWith")}
          </span>
          <span className="flex">
            {offered.map((each) => (
              <label key={each} className={choice}>
                <input type="radio" className="sr-only" name={heading} checked={beside === each} onChange={() => setChosen(each)} />
                {t(besides[each].name)}
              </label>
            ))}
          </span>
        </div>
      )}
      {compared === "reading" ? (
        <Loading>{t("page.loading")}</Loading>
      ) : compared === "failed" ? (
        <Problem>{t("versions.compareFailed")}</Problem>
      ) : differences === null ? (
        <p className={hint}>{t("versions.nothingBeside")}</p>
      ) : (
        <Comparison
          labelledBy={compareTitle}
          sides={{ before: t(besides[beside].name), after: name }}
          differences={differences}
          same={t(besides[beside].same)}
          station={read?.station}
        />
      )}
    </CompareWindow>
  );
}
