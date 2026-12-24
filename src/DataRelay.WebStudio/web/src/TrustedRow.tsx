import { GivenNames } from "./GivenName";
import { useId, useState } from "react";
import { CertificateFacts, datedTexts, Presented } from "./CertificateFacts";
import { commonName, outOfDate, type PlcCertificate } from "./certificates";
import { Fingerprint } from "./Fingerprint";
import { useI18n } from "./i18n";
import { ledgerCell, ledgerRow } from "./Ledger";
import { OpenSign } from "./OpenSign";
import { StatusMark } from "./StatusMark";
import { Button } from "./Button";

// The columns of the trusted certificates' ledger, which the detail spans whole.
const trustedColumns = 5;

type Props = { certificate: PlcCertificate; now: number; onDistrust: () => void };

// A trusted PLC certificate as a row: its name, who presented it, until when it holds and
// its SHA-1, then Stop trusting. Its name is the button, stretched over the row, that
// opens every fact under it for whoever checks it again against the PLC.
export function TrustedRow({ certificate, now, onDistrust }: Props) {
  const { language, t } = useI18n();
  const [open, setOpen] = useState(false);
  const detail = useId();
  const dated = outOfDate(certificate, now);
  const until = new Intl.DateTimeFormat(language, { dateStyle: "medium" }).format(new Date(certificate.notAfter));

  return (
    <>
      <tr className={`${ledgerRow} xl:align-middle`}>
        <td className={`${ledgerCell} max-xl:basis-full`}>
          <h4 className="text-row font-semibold text-text">
            <button
              type="button"
              aria-expanded={open}
              aria-controls={open ? detail : undefined}
              onClick={() => setOpen(!open)}
              className="inline-flex min-h-8 items-center gap-3 text-left xl:whitespace-nowrap after:absolute after:inset-0 after:content-[''] finger:min-h-11"
            >
              {commonName(certificate.subject)}
              <OpenSign open={open} />
            </button>
          </h4>
        </td>
        <td className={`${ledgerCell} text-small text-text-muted`}>
          <span className="max-xl:hidden">{certificate.stations.length > 0 ? <GivenNames names={certificate.stations} language={language} /> : "—"}</span>
          <span className="xl:hidden">
            <Presented stations={certificate.stations} />
          </span>
        </td>
        <td className={`${ledgerCell} whitespace-nowrap text-small ${dated ? "text-hot" : "text-text"}`}>
          <span className="inline-flex items-center gap-2">
            {dated && <StatusMark shape="diamond" />}
            <span className="text-text-muted xl:hidden">{t("certificates.validUntil")}</span>
            {until}
            {dated && ` · ${t(datedTexts[dated])}`}
          </span>
        </td>
        <td className={`${ledgerCell} max-xl:basis-full`}>
          <span className="mr-2 text-small text-text-muted xl:hidden">SHA-1</span>
          <Fingerprint hex={certificate.thumbprint} />
        </td>
        <td className={`${ledgerCell} text-right max-xl:basis-full max-xl:text-left`}>
          <Button type="button" look="secondary" sign="distrust" className="relative max-sm:w-full" onClick={onDistrust}>
            {t("certificates.distrust")}
          </Button>
        </td>
      </tr>
      {open && (
        <tr id={detail} className="border-b border-line bg-plate max-xl:block">
          <td colSpan={trustedColumns} className="px-3 py-4 max-xl:block">
            <CertificateFacts certificate={certificate} now={now} />
          </td>
        </tr>
      )}
    </>
  );
}
