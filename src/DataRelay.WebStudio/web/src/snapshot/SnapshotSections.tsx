import { useI18n } from "../i18n";
import { hint } from "../ui";
import { CopyExportForm } from "../keyCopy/CopyExportForm";
import { CopyRestoreForm } from "../keyCopy/CopyRestoreForm";
import { exportSnapshot, importSnapshot, maxFileBytes, type SnapshotStatus } from "./snapshot";

type Props = { me: string; status: SnapshotStatus | null; restores: boolean; onDone: () => void };

// The data folder, taken as one file and put back from it: two sections side by side on a
// wide screen, under the backup's tile that says whether one is due. Putting one back is
// only for whoever may restore (RestoreSnapshots); taking one is wider.
export function SnapshotSections({ me, status, restores, onDone }: Props) {
  const { t } = useI18n();

  return (
    <>
      <CopyExportForm
        title={t("snapshot.export")}
        hint={t("snapshot.intro")}
        before={<p className={hint}>{t("snapshot.exportHint")}</p>}
        busyLabel={t("snapshot.exporting")}
        saved={(file) => t("snapshot.exported", { file })}
        context={[me, status?.computer ?? ""]}
        computer={status?.computer ?? ""}
        run={exportSnapshot}
        onDone={onDone}
        passwordOptional
      />
      {restores && (
        <CopyRestoreForm
          title={t("snapshot.import")}
          hint={t("snapshot.importHint")}
          busyLabel={t("snapshot.importing")}
          fileLabel={t("snapshot.file")}
          passwordLabel={t("snapshot.filePassword")}
          accept=".drsnapshot"
          maxFileBytes={maxFileBytes}
          unreadable={t("snapshot.damaged")}
          confirmTitle={t("snapshot.importTitle")}
          consequence={t("snapshot.importConsequence")}
          run={importSnapshot}
          onDone={onDone}
          passwordOptional
        />
      )}
    </>
  );
}
