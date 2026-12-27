import { send } from "../access";
import { useI18n } from "../i18n";
import { screenAction, screenFields, stepHeading } from "../StandaloneFrame";
import { quietSubheading } from "../StepRail";
import { CopyRestoreForm } from "./CopyRestoreForm";
import { maxFileBytes } from "./keyCopy";

// Where the replaced key went, null when it is not kept, and why the audit log could not record it.
export interface KeyReplaced {
  setAsideIn: string | null;
  notRecorded: string | null;
}

// Putting the key back from a key copy on a page served while the key is not
// there to use: the copy and its password, sent with the code the page asked
// for (CodeField). Both pages that offer it send the same request to their
// own address. Where it is the way out after another, it reads quieter and is not the
// screen's primary action.
export function RestoreByCode({
  restorePath,
  code,
  consequence,
  onStart,
  onDone,
  quiet = false,
}: {
  restorePath: string;
  code: string;
  consequence: string;
  onStart: () => void;
  onDone: (result: KeyReplaced) => void;
  quiet?: boolean;
}) {
  const { t } = useI18n();

  return (
    <CopyRestoreForm
      title={t("lostKey.restore")}
      hint={t("lostKey.restoreHint")}
      busyLabel={t("lostKey.restoring")}
      fileLabel={t("keyCopy.file")}
      passwordLabel={t("keyCopy.filePassword")}
      accept=".drkey"
      maxFileBytes={maxFileBytes}
      unreadable={t("keyCopy.damaged")}
      confirmTitle={t("lostKey.restoreTitle")}
      consequence={consequence}
      look={{
        form: `${screenFields} space-y-3`,
        heading: quiet ? quietSubheading : stepHeading,
        hint: "text-text-muted",
        action: { look: quiet ? "secondary" : "primary", className: screenAction },
      }}
      run={(file, password) => send<KeyReplaced>(restorePath, { code, file, password })}
      onStart={onStart}
      onDone={onDone}
    />
  );
}
