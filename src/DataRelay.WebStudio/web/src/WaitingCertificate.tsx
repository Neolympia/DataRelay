import { useId } from "react";
import { CertificateFacts, Presented } from "./CertificateFacts";
import { commonName, type PlcCertificate } from "./certificates";
import { useI18n } from "./i18n";
import { StatusMark } from "./StatusMark";
import { Button } from "./Button";
import { hint } from "./ui";

type Props = { certificate: PlcCertificate; now: number; onTrust: () => void; onDiscard: () => void };

// A certificate a PLC presented and nobody has decided on yet: a cut tile, the one thing
// on the page that asks for somebody, with its mark and word, who presented it, the facts
// to compare with the PLC and the two answers.
export function WaitingCertificate({ certificate, now, onTrust, onDiscard }: Props) {
  const { t } = useI18n();
  const id = useId();

  return (
    <article aria-labelledby={id} className="tile tile-head space-y-4 bg-(--face) p-5 sm:p-6">
      <div className="flex flex-wrap items-start justify-between gap-4">
        <div className="min-w-0 space-y-1">
          <p className="flex items-center gap-2 font-mono text-label uppercase text-warn">
            <StatusMark shape="warn" />
            {t("certificates.pending")}
          </p>
          <h4 id={id} className="text-block-title font-semibold text-text [overflow-wrap:anywhere]">
            {commonName(certificate.subject)}
          </h4>
          <p className={hint}>
            <Presented stations={certificate.stations} />
          </p>
        </div>
        <div className="flex flex-wrap gap-2 max-sm:w-full max-sm:*:flex-1">
          <Button type="button" look="primary" sign="trust" onClick={onTrust}>
            {t("certificates.trust")}
          </Button>
          <Button type="button" look="secondary" sign="remove" onClick={onDiscard}>
            {t("certificates.discard")}
          </Button>
        </div>
      </div>
      <CertificateFacts certificate={certificate} now={now} />
    </article>
  );
}
