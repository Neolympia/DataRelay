import { useEffect, useState } from "react";
import { commonName, listOwnCertificates, type OwnCertificate } from "./certificates";
import { Fingerprint } from "./Fingerprint";
import { useI18n } from "./i18n";
import { Ledger, ledgerCell, ledgerRow } from "./Ledger";
import { pieceText } from "./pieceLabel";
import { StatusMark } from "./StatusMark";

// DataRelay's own identity, under the PLCs' certificates: what each PLC has to trust, and
// what browsers see, one row each. It changes only at a start, so it is read once.
export function OwnCertificates() {
  const { t } = useI18n();
  const [own, setOwn] = useState<OwnCertificate[]>([]);

  useEffect(() => {
    void listOwnCertificates().then((next) => setOwn(next ?? []));
  }, []);

  if (own.length === 0) {
    return null;
  }

  const heads = [
    { label: t("certificates.protocolHead") },
    { label: t("certificates.name") },
    { label: t("certificates.validUntil") },
    { label: "SHA-256", wide: true },
  ];

  return (
    <Ledger title={t("certificates.ownTitle")} intro={t("certificates.ownHint")} count={own.length} heads={heads}>
      {own.map((certificate) => (
        <OwnCertificateRow key={certificate.sha256} certificate={certificate} />
      ))}
    </Ledger>
  );
}

function OwnCertificateRow({ certificate }: { certificate: OwnCertificate }) {
  const { language, t } = useI18n();
  const until = new Intl.DateTimeFormat(language, { dateStyle: "medium" }).format(new Date(certificate.notAfter));

  return (
    <tr className={`${ledgerRow} xl:align-middle`}>
      <td className={`${ledgerCell} max-xl:basis-full`}>
        <h4 className="whitespace-nowrap text-row font-semibold text-text">
          {certificate.protocol === null
            ? t("certificates.ownHttps")
            : t("certificates.ownProtocol", { protocol: pieceText(t, certificate.protocol), type: certificate.keyType ?? "" })}
        </h4>
      </td>
      <td className={`${ledgerCell} text-small text-text-muted`}>{commonName(certificate.subject)}</td>
      <td className={`${ledgerCell} whitespace-nowrap text-small ${certificate.expired ? "text-hot" : "text-text"}`}>
        <span className="inline-flex items-center gap-2">
          {certificate.expired && <StatusMark shape="diamond" />}
          <span className="text-text-muted xl:hidden">{t("certificates.validUntil")}</span>
          {until}
          {certificate.expired && ` · ${t("certificates.expired")}`}
        </span>
      </td>
      <td className={`${ledgerCell} max-xl:basis-full`}>
        <span className="mr-2 text-small text-text-muted xl:hidden">SHA-256</span>
        <Fingerprint hex={certificate.sha256} />
      </td>
    </tr>
  );
}
