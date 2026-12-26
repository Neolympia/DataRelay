import { useI18n } from "../i18n";
import { hint } from "../ui";
import { CopyExportForm } from "./CopyExportForm";
import { exportKeyCopy } from "./keyCopy";

type Props = { me: string; computer: string; onDone: () => void };

// The data key alone, under a password, beside the snapshot it opens. Only
// offered to the owner, who types their own password again: whoever holds both,
// or the data folder and this, reads everything DataRelay keeps. It is put back on the page served
// while the key will not open, never here. Whether one is due is said on the
// backup's tile above.
export function KeyCopySection({ me, computer, onDone }: Props) {
  const { t } = useI18n();

  return (
    <CopyExportForm
      title={t("keyCopy.export")}
      hint={t("keyCopy.intro")}
      before={<p className={hint}>{t("keyCopy.exportHint")}</p>}
      busyLabel={t("keyCopy.exporting")}
      saved={(file) => t("keyCopy.exported", { file })}
      context={[me, computer]}
      computer={computer}
      run={exportKeyCopy}
      onDone={onDone}
      asksOwnPassword
    />
  );
}
