import { outOfDate, type PlcCertificate } from "./certificates";
import { Fingerprint } from "./Fingerprint";
import { GivenNames } from "./GivenName";
import { useI18n } from "./i18n";
import { StatusMark } from "./StatusMark";
import { facts } from "./ui";

type Props = { certificate: PlcCertificate; now: number };

// Everything an operator compares with the PLC before deciding: who it says it is, who
// issued it, when it is valid, and both fingerprints. Dates outside the certificate's own
// carry a diamond and their word, a missing revocation list a triangle and what to do
// about it, never colour alone.
export function CertificateFacts({ certificate, now }: Props) {
  const { language, t } = useI18n();
  const date = (instant: string) => new Intl.DateTimeFormat(language, { dateStyle: "medium" }).format(new Date(instant));
  const dated = outOfDate(certificate, now);
  const selfSigned = certificate.issuer === certificate.subject;

  return (
    <div className="space-y-3">
      <dl className={facts}>
        <dt className="text-text-muted">{t("certificates.subject")}</dt>
        <dd className="text-text [overflow-wrap:anywhere]">{certificate.subject}</dd>
        <dt className="text-text-muted">{t("certificates.issuer")}</dt>
        <dd className="text-text [overflow-wrap:anywhere]">{selfSigned ? t("certificates.selfSigned") : certificate.issuer}</dd>
        {certificate.applicationUri !== null && (
          <>
            <dt className="text-text-muted">{t("certificates.applicationUri")}</dt>
            <dd className="text-text [overflow-wrap:anywhere]">{certificate.applicationUri}</dd>
          </>
        )}
        <dt className="text-text-muted">{t("certificates.validity")}</dt>
        <dd className={`flex items-center gap-2 ${dated ? "text-hot" : "text-text"}`}>
          {dated && <StatusMark shape="diamond" />}
          <span>
            {t("certificates.validFromTo", { from: date(certificate.notBefore), to: date(certificate.notAfter) })}
            {dated && ` · ${t(datedTexts[dated])}`}
          </span>
        </dd>
        <FingerprintFacts certificate={certificate} />
      </dl>
      {certificate.revocationListMissing && (
        <p className="flex gap-2 text-small text-warn">
          <StatusMark shape="warn" className="mt-1" />
          {t("certificates.revocationMissing")}
        </p>
      )}
    </div>
  );
}

// Both fingerprints as facts, on the page and in the window that decides on them, where
// the last comparison with the PLC is made.
export function FingerprintFacts({ certificate }: { certificate: Pick<PlcCertificate, "thumbprint" | "sha256"> }) {
  return (
    <>
      <dt className="text-text-muted">SHA-1</dt>
      <dd>
        <Fingerprint hex={certificate.thumbprint} />
      </dd>
      <dt className="text-text-muted">SHA-256</dt>
      <dd>
        <Fingerprint hex={certificate.sha256} />
      </dd>
    </>
  );
}

export const datedTexts = { expired: "certificates.expired", early: "certificates.notYetValid" } as const;

// Which stations presented a certificate since the service started, or that none did.
export function Presented({ stations }: { stations: string[] }) {
  const { language, t, tn } = useI18n();
  return stations.length > 0 ? tn("certificates.presentedBy", { stations: <GivenNames names={stations} language={language} /> }) : t("certificates.noStation");
}
