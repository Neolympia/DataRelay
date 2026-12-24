import { useEffect, useState } from "react";
import { GivenName } from "../GivenName";
import { useI18n } from "../i18n";
import { Ledger } from "../Ledger";
import { Loading } from "../Loading";
import { useOpenStation } from "../openStation";
import { PageFrame } from "../PageFrame";
import { Problem } from "../Problem";
import { ReasonDialog } from "../ReasonDialog";
import { hint } from "../ui";
import { CompareVersion } from "./CompareVersion";
import { VersionRow } from "./VersionRow";
import { goBackTo, listVersions, type VersionSummary } from "./versions";

// The open station's versions, the newest first. A version is compared before it is gone
// back to; once it runs, the station's page opens, where how it connects is seen and
// what the change left to look at is said.
export function OpenVersions() {
  const { t, tn } = useI18n();
  const { tile, applies, detail, changed, setChangeWarnings, go } = useOpenStation();
  const [list, setList] = useState<VersionSummary[] | "reading" | "failed">("reading");
  const [comparing, setComparing] = useState<VersionSummary | null>(null);
  const [goingBack, setGoingBack] = useState<number | null>(null);
  const station = tile.key;
  const name = <GivenName name={tile.name} named={tile.named} />;

  // Read again with the station, whatever has it read again.
  useEffect(() => {
    let cancelled = false;
    void listVersions(station).then((read) => {
      if (!cancelled) {
        // A read that fails leaves the list shown as it was.
        setList((shown) => read ?? (typeof shown === "string" ? "failed" : shown));
      }
    });
    return () => {
      cancelled = true;
    };
  }, [station, detail]);

  return (
    <PageFrame title={t("versions.title")} back={{ label: name, onBack: () => go(station) }} intro={t("versions.intro")}>
      {list === "reading" ? (
        <Loading>{t("page.loading")}</Loading>
      ) : list === "failed" ? (
        <Problem>{t("versions.unavailable")}</Problem>
      ) : (
        <Ledger
          title={t("versions.applied")}
          count={list.length}
          empty={<p className={hint}>{t("versions.none")}</p>}
          heads={[{ label: t("versions.version") }, { label: t("audit.when") }, { label: t("audit.reason"), wide: true }, { label: t("audit.actor") }]}
        >
          {list.map((version) => (
            <VersionRow key={version.number} version={version} onOpen={() => setComparing(version)} />
          ))}
        </Ledger>
      )}
      {comparing && (
        <CompareVersion
          station={station}
          number={comparing.number}
          onGoBack={
            applies && !comparing.online
              ? () => {
                  setComparing(null);
                  setGoingBack(comparing.number);
                }
              : null
          }
          onClose={() => setComparing(null)}
        />
      )}
      {goingBack !== null && (
        <ReasonDialog
          title={tn("versions.goBackTitle", { name, number: goingBack })}
          consequence={t("versions.goBackConsequence")}
          confirm={t("versions.goBack")}
          sign="goBack"
          onConfirm={(reason) => goBackTo(station, goingBack, reason)}
          onDone={({ warnings }) => {
            setChangeWarnings(warnings);
            changed();
            go(station);
          }}
          onClose={() => setGoingBack(null)}
        />
      )}
    </PageFrame>
  );
}
