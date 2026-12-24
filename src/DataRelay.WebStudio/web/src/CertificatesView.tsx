import { useCallback, useEffect, useId, useState, type ReactNode } from "react";
import { keepsPlcCertificates, useCatalog } from "./catalog";
import { FingerprintFacts } from "./CertificateFacts";
import { certificates, commonName, listCertificates, type PlcCertificate } from "./certificates";
import type { GlyphName } from "./Glyph";
import { useI18n } from "./i18n";
import type { Key } from "./i18n/en";
import { Ledger, ListTitle } from "./Ledger";
import { OwnCertificates } from "./OwnCertificates";
import { PageFrame } from "./PageFrame";
import { ReasonDialog } from "./ReasonDialog";
import { StatusMark } from "./StatusMark";
import { TrustedRow } from "./TrustedRow";
import { facts, hint } from "./ui";
import { WaitingCertificate } from "./WaitingCertificate";

// How often the list is read again while the page is open, so a PLC that
// has just been refused shows up while somebody waits for it.
const RefreshMs = 5000;

type Change = "trust" | "distrust" | "discard";

type Asking = { certificate: PlcCertificate; change: Change };

const changeTexts: Record<Change, { title: Key; consequence: Key; confirm: Key; sign: GlyphName; danger: boolean }> = {
  trust: { title: "certificates.trustTitle", consequence: "certificates.trustConsequence", confirm: "certificates.trust", sign: "trust", danger: false },
  distrust: {
    title: "certificates.distrustTitle",
    consequence: "certificates.distrustConsequence",
    confirm: "certificates.distrust",
    sign: "distrust",
    danger: true,
  },
  discard: {
    title: "certificates.discardTitle",
    consequence: "certificates.discardConsequence",
    confirm: "certificates.discard",
    sign: "remove",
    danger: true,
  },
};

// The PLC certificates waiting for a decision first, as tiles, since deciding on them is
// what the page is for; then those trusted, in a ledger; last DataRelay's own, which
// change only at a start. Only offered to whoever may manage certificates; every change
// goes into the audit log with who made it.
export function CertificatesView({ children }: { children?: ReactNode }) {
  const { t } = useI18n();
  const [all, setAll] = useState<PlcCertificate[] | null>(null);
  const [asking, setAsking] = useState<Asking | null>(null);
  // When the list was read, against which validity is judged; drawing the
  // page never reads the clock itself.
  const [now, setNow] = useState(() => Date.now());
  const plcCertificates = keepsPlcCertificates(useCatalog());
  const waitingId = useId();

  const reload = useCallback(() => {
    // A read that fails leaves the list as it was rather than showing an
    // installation with no certificates.
    void listCertificates().then((next) => {
      if (next !== null) {
        setAll(next);
        setNow(Date.now());
      }
    });
  }, []);

  useEffect(() => {
    reload();
    const timer = window.setInterval(reload, RefreshMs);
    return () => window.clearInterval(timer);
  }, [reload]);

  const waiting = all?.filter((certificate) => certificate.standing === "Rejected") ?? [];
  const trusted = all?.filter((certificate) => certificate.standing === "Trusted") ?? [];
  const close = () => {
    setAsking(null);
    reload();
  };
  const heads = [
    { label: t("certificates.name") },
    { label: t("certificates.presentedHead") },
    { label: t("certificates.validUntil") },
    { label: "SHA-1", wide: true },
    { label: "" },
  ];

  return (
    <PageFrame
      title={t("nav.certificates")}
      intro={t("certificates.intro")}
      status={plcCertificates && all !== null && <Standing waiting={waiting.length} trusted={trusted.length} />}
    >
      {children}
      {plcCertificates && all !== null && (
        <>
          <section aria-labelledby={waitingId} className="space-y-3">
            <ListTitle id={waitingId} title={t("certificates.waiting")} count={waiting.length} />
            {waiting.length === 0 && <p className={`${hint} border-t border-line pt-3`}>{t("certificates.noneWaiting")}</p>}
            {waiting.map((certificate) => (
              <WaitingCertificate
                key={certificate.thumbprint}
                certificate={certificate}
                now={now}
                onTrust={() => setAsking({ certificate, change: "trust" })}
                onDiscard={() => setAsking({ certificate, change: "discard" })}
              />
            ))}
          </section>

          <Ledger title={t("certificates.trusted")} count={trusted.length} heads={heads} empty={<p className={hint}>{t("certificates.noneTrusted")}</p>}>
            {trusted.map((certificate) => (
              <TrustedRow key={certificate.thumbprint} certificate={certificate} now={now} onDistrust={() => setAsking({ certificate, change: "distrust" })} />
            ))}
          </Ledger>
        </>
      )}

      <OwnCertificates />

      {asking && (
        <ReasonDialog
          title={t(changeTexts[asking.change].title, { subject: commonName(asking.certificate.subject) })}
          consequence={t(changeTexts[asking.change].consequence)}
          confirm={t(changeTexts[asking.change].confirm)}
          sign={changeTexts[asking.change].sign}
          optional
          danger={changeTexts[asking.change].danger}
          onConfirm={(reason) => certificates[asking.change](asking.certificate.thumbprint, reason)}
          onDone={close}
          onClose={close}
        >
          <dl className={facts}>
            <FingerprintFacts certificate={asking.certificate} />
          </dl>
        </ReasonDialog>
      )}
    </PageFrame>
  );
}

// Under the title: how many wait for a decision, with the warning's triangle while one
// does, and how many are trusted.
function Standing({ waiting, trusted }: { waiting: number; trusted: number }) {
  const { t } = useI18n();

  return (
    <p className="flex flex-wrap items-center gap-x-5 gap-y-1 font-mono text-label uppercase">
      {waiting > 0 ? (
        <span className="flex items-center gap-2 text-warn">
          <StatusMark shape="warn" />
          {t("certificates.pendingCount", { count: waiting })}
        </span>
      ) : (
        <span className="flex items-center gap-2 text-text-muted">
          <StatusMark shape="filled" className="text-acid" />
          {t("certificates.nonePending")}
        </span>
      )}
      <span className="text-text-dim">{t("certificates.trustedCount", { count: trusted })}</span>
    </p>
  );
}
