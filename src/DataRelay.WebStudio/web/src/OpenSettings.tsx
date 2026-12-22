import { DeleteStation } from "./DeleteStation";
import { FormSection } from "./FormSection";
import { GivenName } from "./GivenName";
import { useI18n } from "./i18n";
import { useOpenStation } from "./openStation";
import { PageFrame } from "./PageFrame";
import { StationSettingsPage } from "./StationSettingsPage";
import { Loading } from "./Loading";
import { StatusMark } from "./StatusMark";
import { hint } from "./ui";

// The open station's settings; the transactions go back as the file has them. Deleting
// the station's file is the last section, with the rest of what concerns the file, away
// from the actions on what runs.
export function OpenSettings() {
  const { t, tn } = useI18n();
  const { tile, ready, file, stationProblems, stationWarnings, changes, readAfter, save, listChanged, go } = useOpenStation();

  return (
    <PageFrame
      title={t("settings.title")}
      back={{ label: <GivenName name={tile.name} named={tile.named} />, onBack: () => go(tile.key) }}
      intro={tn("settings.hint", { name: <GivenName name={tile.name} named={tile.named} /> })}
      status={
        // Read-only as the transaction's own head says it: the hollow mark and the word, then why.
        ready && file !== null && changes === null ? (
          <p className="flex flex-wrap items-center gap-x-4 gap-y-1">
            <span className="inline-flex shrink-0 items-center gap-2 font-mono text-label uppercase text-text-muted">
              <StatusMark shape="hollow" className="text-text-dim" />
              {t("prog.state.readOnly")}
            </span>
            <span className={hint}>{t("settings.readOnly")}</span>
          </p>
        ) : undefined
      }
    >
      {!ready ? (
        <Loading>{t("dashboard.loading")}</Loading>
      ) : file === null ? (
        <p className={hint}>{t("settings.none")}</p>
      ) : (
        <StationSettingsPage
          file={file}
          problems={stationProblems}
          warnings={stationWarnings}
          readAfter={readAfter}
          onSave={changes && save}
          deletion={
            changes && (
              <FormSection title={t("station.deleteSection")} intro={t(tile.live ? "station.deleteRunning" : "station.deleteConsequence")}>
                <DeleteStation
                  tile={tile}
                  onDeleted={() => {
                    listChanged();
                    go(null);
                  }}
                />
              </FormSection>
            )
          }
        />
      )}
    </PageFrame>
  );
}
