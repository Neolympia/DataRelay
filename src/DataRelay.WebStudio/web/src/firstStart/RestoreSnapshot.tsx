import { useState, type FormEvent } from "react";
import type { Refused } from "../access";
import { maxFileBytes as maxSnapshotBytes } from "../snapshot/snapshot";
import { useI18n } from "../i18n";
import { base64, maxFileBytes as maxKeyCopyBytes } from "../keyCopy/keyCopy";
import { Back } from "../Back";
import { ScreenTitle, screenAction, stepText } from "../StandaloneFrame";
import { Button } from "../Button";
import { caption, field, fieldLabel } from "../ui";
import { useRefusal } from "../useRefusal";
import { FileDrop } from "./FileDrop";
import { restoreInstallation } from "./firstStart";
import { KeySign, SnapshotSign } from "./icons";
import { Problem } from "../Problem";

// Reads a chosen file, or says it cannot: too large to be one DataRelay
// wrote, or gone since it was chosen, with the drive that held it.
async function contentOf(file: File, maxBytes: number): Promise<string | null> {
  if (file.size > maxBytes) {
    return null;
  }
  try {
    return base64(new Uint8Array(await file.arrayBuffer()));
  } catch {
    return null;
  }
}

// The snapshot and the key copy of the installation this one replaces, side
// by side, each with its password. Nothing changes until the server has
// opened both, the snapshot under the copy's key; from another computer it
// asks for the one-time code, as the first account does, once the server
// has said so.
export function RestoreSnapshot({ onBack, onRestored }: { onBack: () => void; onRestored: () => void }) {
  const { t } = useI18n();
  const explain = useRefusal();
  const [snapshot, setSnapshot] = useState<File | null>(null);
  const [keyCopy, setKeyCopy] = useState<File | null>(null);
  const [snapshotPassword, setSnapshotPassword] = useState("");
  const [keyCopyPassword, setKeyCopyPassword] = useState("");
  const [code, setCode] = useState("");
  const [needsCode, setNeedsCode] = useState(false);
  const [busy, setBusy] = useState(false);
  const [refusal, setRefusal] = useState<Refused | null>(null);
  const [unreadable, setUnreadable] = useState<string | null>(null);

  async function restore(event: FormEvent) {
    event.preventDefault();
    if (snapshot === null || keyCopy === null) {
      return;
    }
    setBusy(true);
    setRefusal(null);
    setUnreadable(null);
    const [snapshotContent, keyCopyContent] = await Promise.all([contentOf(snapshot, maxSnapshotBytes), contentOf(keyCopy, maxKeyCopyBytes)]);
    if (snapshotContent === null || keyCopyContent === null) {
      setBusy(false);
      setUnreadable(t(snapshotContent === null ? "snapshot.damaged" : "keyCopy.damaged"));
      return;
    }

    const outcome = await restoreInstallation({
      code: code === "" ? undefined : code,
      keyCopy: keyCopyContent,
      keyCopyPassword,
      snapshot: snapshotContent,
      snapshotPassword,
    });
    setBusy(false);
    if (outcome.ok) {
      onRestored();
      return;
    }
    if (outcome.code === "access.setupNeedsCode") {
      setNeedsCode(true);
    }
    setRefusal(outcome);
  }

  const ready = snapshot !== null && keyCopy !== null && keyCopyPassword !== "" && (!needsCode || code.trim() !== "");

  return (
    <form onSubmit={(event) => void restore(event)} className="space-y-10">
      <div className="space-y-4">
        <Back label={t("firstStart.back")} onBack={onBack} />
        <ScreenTitle>{t("firstStart.restoreTitle")}</ScreenTitle>
        <p className={stepText}>{t("firstStart.restoreIntro")}</p>
      </div>

      <div className="grid gap-5 md:grid-cols-2">
        <div className="flex flex-col gap-3">
          <FileDrop
            id="first-start-snapshot"
            title={t("firstStart.snapshot")}
            hint={t("firstStart.snapshotHint")}
            accept=".drsnapshot"
            icon={<SnapshotSign />}
            file={snapshot}
            onFile={setSnapshot}
          />
          <label className={fieldLabel}>
            <span>{t("snapshot.filePassword")}</span>
            <input className={field} type="password" autoComplete="off" value={snapshotPassword} onChange={(e) => setSnapshotPassword(e.target.value)} />
          </label>
        </div>

        <div className="flex flex-col gap-3">
          <FileDrop
            id="first-start-key-copy"
            title={t("firstStart.keyCopy")}
            hint={t("firstStart.keyCopyHint")}
            accept=".drkey"
            icon={<KeySign />}
            file={keyCopy}
            onFile={setKeyCopy}
          />
          <label className={fieldLabel}>
            <span>{t("keyCopy.filePassword")}</span>
            <input className={field} type="password" autoComplete="off" value={keyCopyPassword} onChange={(e) => setKeyCopyPassword(e.target.value)} />
          </label>
        </div>
      </div>

      {needsCode && (
        <label className={`${fieldLabel} max-w-md`}>
          <span>{t("access.code")}</span>
          <input
            className={`${field} font-mono uppercase tracking-wider`}
            value={code}
            onChange={(e) => setCode(e.target.value)}
            placeholder="XXXXX-XXXXX"
            autoComplete="off"
          />
          <span className={`block ${caption}`}>{t("access.codeHint")}</span>
        </label>
      )}

      <div className="space-y-3">
        {unreadable && <Problem>{unreadable}</Problem>}
        {refusal && <Problem>{explain(refusal)}</Problem>}
        <Button type="submit" look="primary" sign="restore" className={screenAction} disabled={busy || !ready}>
          {busy ? t("firstStart.restoring") : t("firstStart.restore")}
        </Button>
      </div>
    </form>
  );
}
