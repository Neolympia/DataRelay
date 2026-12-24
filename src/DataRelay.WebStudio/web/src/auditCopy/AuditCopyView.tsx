import { useCallback, useEffect, useState, type FormEvent, type ReactNode } from "react";
import type { Refused } from "../access";
import { ConfirmDialog } from "../ConfirmDialog";
import { FilePicker } from "../FilePicker";
import { Fingerprint } from "../Fingerprint";
import { FormSection } from "../FormSection";
import { useI18n } from "../i18n";
import { PageFrame } from "../PageFrame";
import { Problem } from "../Problem";
import { StatusMark } from "../StatusMark";
import { Button } from "../Button";
import { caption, field, fieldLabel, hint } from "../ui";
import { useRefusal } from "../useRefusal";
import {
  copyLooks,
  readAuditCopy,
  saveAuditCopy,
  sinceText,
  statusKey,
  stopAuditCopy,
  usualPort,
  type AuditCopyStatus,
  type AuditCopyView as View,
} from "./auditCopy";

// How often the status is asked again while the page is open.
const refreshMs = 5000;

const nothingSet: View = {
  host: null,
  port: null,
  trustedCertificates: null,
  fingerprints: [],
  status: { state: "Off", problem: null, since: null, copiedThrough: 0 },
};

// Where a copy of the audit log goes, so that rewriting the log on this
// computer is caught by the copy elsewhere. Only the administrator changes
// it: the destination decides who can read every entry. How the copy goes
// stands under the title, as a station's state does.
export function AuditCopyView({ children }: { children?: ReactNode }) {
  const { t } = useI18n();
  const [view, setView] = useState<View | null>(null);
  const [unreadable, setUnreadable] = useState(false);

  // A read that fails keeps what was shown, and says the status may be old.
  const reload = useCallback(() => {
    void readAuditCopy().then((next) => {
      setUnreadable(next === null);
      if (next !== null) {
        setView(next);
      }
    });
  }, []);

  useEffect(reload, [reload]);
  useEffect(() => {
    const timer = setInterval(reload, refreshMs);
    return () => clearInterval(timer);
  }, [reload]);

  return (
    <PageFrame title={t("nav.auditCopy")} intro={t("auditCopy.intro")} status={view !== null && <CopyStatus status={view.status} />}>
      {children}
      {unreadable && <Problem>{t("network.notRead")}</Problem>}
      {/* A new destination, or none, starts the form again from what is saved. */}
      {view !== null && <DestinationForm key={view.host ?? ""} view={view} onChanged={setView} />}
      {view !== null && view.fingerprints.length > 0 && (
        <FormSection title={t("auditCopy.fingerprints")}>
          <ul className="space-y-1">
            {view.fingerprints.map((each) => (
              <li key={each}>
                <Fingerprint hex={each} />
              </li>
            ))}
          </ul>
        </FormSection>
      )}
      {view !== null && view.host !== null && <StopSection onStopped={() => setView(nothingSet)} />}
    </PageFrame>
  );
}

function CopyStatus({ status }: { status: AuditCopyStatus }) {
  const { language, t } = useI18n();
  const look = copyLooks[status.state];

  return (
    <div className="space-y-1">
      <p className={`flex items-center gap-2 font-mono text-label uppercase ${look.colour}`}>
        <StatusMark shape={look.shape} />
        {t(look.word)}
      </p>
      <p className="max-w-[65ch] text-small text-text-muted">{t(statusKey(status), { when: sinceText(status, language), sequence: status.copiedThrough })}</p>
    </div>
  );
}

// The form starts from what is saved, or from the usual port when nothing
// is, and keeps what is typed while the status above it refreshes.
function DestinationForm({ view, onChanged }: { view: View; onChanged: (next: View) => void }) {
  const { t } = useI18n();
  const explain = useRefusal();
  const [host, setHost] = useState(view.host ?? "");
  const [port, setPort] = useState(String(view.port ?? usualPort));
  const [certificates, setCertificates] = useState(view.trustedCertificates ?? "");
  const [loaded, setLoaded] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<Refused | null>(null);

  async function save(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    const outcome = await saveAuditCopy({ host: host.trim(), port: Number(port), trustedCertificates: certificates });
    setBusy(false);
    if (!outcome.ok) {
      setError(outcome);
      return;
    }
    setError(null);
    onChanged(outcome.data);
  }

  // The file's name stays beside the button, and is what a screen reader hears with it.
  async function load(chosen: File | null) {
    if (chosen !== null) {
      setCertificates(await chosen.text());
      setLoaded(chosen.name);
    }
  }

  return (
    <FormSection title={t("auditCopy.destination")} onSubmit={(event) => void save(event)} ruled={false}>
      <div className="grid gap-3 sm:grid-cols-[1fr_8rem]">
        <label className={fieldLabel}>
          <span>{t("auditCopy.hostLabel")}</span>
          <input className={field} value={host} onChange={(e) => setHost(e.target.value)} autoComplete="off" />
        </label>
        <label className={fieldLabel}>
          <span>{t("auditCopy.portLabel")}</span>
          <input className={field} type="number" min={1} max={65535} value={port} onChange={(e) => setPort(e.target.value)} />
        </label>
      </div>
      <div className="space-y-2">
        <label className={fieldLabel}>
          <span>{t("auditCopy.certificateLabel")}</span>
          <textarea
            className={`${field} h-32 font-mono text-label`}
            value={certificates}
            onChange={(e) => setCertificates(e.target.value)}
            spellCheck={false}
            placeholder="-----BEGIN CERTIFICATE-----"
          />
        </label>
        <FilePicker label={t("auditCopy.certificateFile")} accept=".pem,.crt,.cer" chosen={loaded} onChoose={(chosen) => void load(chosen)} />
        <p className={hint}>{t("auditCopy.certificateHint")}</p>
      </div>
      <p className={caption}>{t("auditCopy.sizeHint")}</p>
      <Button type="submit" look="primary" sign="save" disabled={busy || host.trim() === ""}>
        {busy ? t("auditCopy.saving") : t("auditCopy.save")}
      </Button>
      {error && <Problem>{explain(error)}</Problem>}
    </FormSection>
  );
}

// Stopping takes a protection away, so it stands apart at the foot with what it means,
// as a station's deletion does, and is asked for again in a window.
function StopSection({ onStopped }: { onStopped: () => void }) {
  const { t } = useI18n();
  const explain = useRefusal();
  const [asking, setAsking] = useState(false);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<Refused | null>(null);

  async function stop(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    const outcome = await stopAuditCopy();
    setBusy(false);
    setAsking(false);
    if (!outcome.ok) {
      setError(outcome);
      return;
    }
    setError(null);
    onStopped();
  }

  return (
    <FormSection title={t("auditCopy.stop")} intro={t("auditCopy.stopConsequence")}>
      <Button type="button" look="secondary" sign="stop" disabled={busy} onClick={() => setAsking(true)}>
        {t("auditCopy.stop")}
      </Button>
      {error && <Problem>{explain(error)}</Problem>}
      {asking && (
        <ConfirmDialog
          id="stop-copy-title"
          title={t("auditCopy.stopTitle")}
          consequence={t("auditCopy.stopConsequence")}
          confirm={t("auditCopy.stop")}
          sign="stop"
          busy={busy}
          onClose={() => setAsking(false)}
          onConfirm={(event) => void stop(event)}
        />
      )}
    </FormSection>
  );
}
