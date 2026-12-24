import { useState, type FormEvent } from "react";
import { FilePicker } from "../FilePicker";
import { FormSection } from "../FormSection";
import { useI18n } from "../i18n";
import type { Outcome, Refused } from "../access";
import { Modal } from "../Modal";
import { Button, type ButtonLook } from "../Button";
import { field, fieldLabel, windowFrame, windowNarrow, windowTitle } from "../ui";
import { WindowAnswers } from "../WindowAnswers";
import { useRefusal } from "../useRefusal";
import { base64 } from "./keyCopy";
import { Problem } from "../Problem";

// Brings a copy back from a file and its password, the same for both kinds of
// copy. It replaces what the plant relies on, so it asks first. Where the
// password is optional, the server says when the file needs one.
export function CopyRestoreForm<T>({
  title,
  hint,
  busyLabel,
  fileLabel,
  passwordLabel,
  accept,
  maxFileBytes,
  unreadable,
  confirmTitle,
  consequence,
  run,
  onDone,
  onStart,
  look,
  passwordOptional = false,
}: {
  title: string;
  hint: string;
  busyLabel: string;
  fileLabel: string;
  passwordLabel: string;
  accept: string;
  maxFileBytes: number;
  unreadable: string;
  confirmTitle: string;
  consequence: string;
  run: (file: string, password: string) => Promise<Outcome<T>>;
  onDone: (result: T) => void;
  onStart?: () => void;
  // A page of its own, before sign-in, passes its frame, heading and action; in the studio
  // it is a section of its page, restoring with a secondary button.
  look?: { form: string; heading: string; hint: string; action: { look: ButtonLook; className: string } };
  passwordOptional?: boolean;
}) {
  const { t } = useI18n();
  const explain = useRefusal();
  const [file, setFile] = useState<File | null>(null);
  const [password, setPassword] = useState("");
  const [asking, setAsking] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<Refused | null>(null);
  const [isUnreadable, setIsUnreadable] = useState(false);

  function ask(event: FormEvent) {
    event.preventDefault();
    onStart?.();
    setAsking(true);
  }

  const fields = (
    <>
      <FilePicker
        label={t("files.choose")}
        field={fileLabel}
        accept={accept}
        chosen={file?.name ?? ""}
        onChoose={(chosen) => {
          setIsUnreadable(chosen !== null && chosen.size > maxFileBytes);
          setFile(chosen);
        }}
      />
      <label className={fieldLabel}>
        <span>{passwordLabel}</span>
        <input className={field} type="password" autoComplete="off" value={password} onChange={(e) => setPassword(e.target.value)} />
      </label>
      <Button
        type="submit"
        look={look?.action.look ?? "secondary"}
        sign="restore"
        className={look?.action.className}
        disabled={busy || file === null || isUnreadable || (!passwordOptional && password === "")}
      >
        {title}
      </Button>
      {isUnreadable && <Problem>{unreadable}</Problem>}
      {error && <Problem>{explain(error)}</Problem>}
    </>
  );

  async function restore(event: FormEvent) {
    event.preventDefault();
    if (file === null) {
      return;
    }
    setBusy(true);
    let bytes: ArrayBuffer;
    try {
      bytes = await file.arrayBuffer();
    } catch {
      // The drive holding the file may have gone since it was chosen. The choice
      // is emptied, so the same file can be picked again once the drive is back.
      setFile(null);
      setError(null);
      setBusy(false);
      setAsking(false);
      setIsUnreadable(true);
      return;
    }
    const outcome = await run(base64(new Uint8Array(bytes)), password);
    setBusy(false);
    setAsking(false);
    if (!outcome.ok) {
      setError(outcome);
      return;
    }
    setPassword("");
    setError(null);
    onDone(outcome.data);
  }

  return (
    <>
      {look === undefined ? (
        <FormSection title={title} intro={hint} onSubmit={ask}>
          {fields}
        </FormSection>
      ) : (
        <form onSubmit={ask} className={look.form}>
          <h2 className={look.heading}>{title}</h2>
          <p className={look.hint}>{hint}</p>
          {fields}
        </form>
      )}

      {asking && (
        <Modal
          onClose={() => setAsking(false)}
          labelledBy="restore-title"
          onSubmit={(event) => void restore(event)}
          className={`${windowNarrow} space-y-4 ${windowFrame}`}
        >
          <h2 id="restore-title" className={windowTitle}>
            {confirmTitle}
          </h2>
          <p className="text-small text-text-muted">{consequence}</p>
          {file !== null && <p className="break-all font-mono text-label text-text">{file.name}</p>}
          <WindowAnswers confirm={busy ? busyLabel : title} sign="restore" disabled={busy} onCancel={() => setAsking(false)} focus="confirm" />
        </Modal>
      )}
    </>
  );
}
