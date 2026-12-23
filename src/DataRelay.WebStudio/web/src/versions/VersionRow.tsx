import { useI18n } from "../i18n";
import { ledgerCell, ledgerRow } from "../Ledger";
import { StatusMark } from "../StatusMark";
import type { VersionSummary } from "./versions";

type Props = { version: VersionSummary; onOpen: () => void };

// One version in its station's ledger: its number, when, why and by whom it was applied.
// Its name is the button, stretched over the row, that sets it beside what runs. One
// whose file will not open says so and opens nothing.
export function VersionRow({ version, onOpen }: Props) {
  const { language, t } = useI18n();
  const { number, origin, online } = version;
  const name = t("versions.name", { number });

  return (
    <tr className={`${ledgerRow} xl:align-middle`}>
      <td className={`${ledgerCell} max-xl:basis-full xl:whitespace-nowrap`}>
        <div className="flex flex-wrap items-center gap-x-3 gap-y-1.5 xl:flex-nowrap">
          {origin === null ? (
            <span className="text-row font-semibold text-text-dim">{name}</span>
          ) : (
            <button
              type="button"
              onClick={onOpen}
              className="min-h-8 text-left text-row font-semibold text-text after:absolute after:inset-0 after:content-[''] finger:min-h-11"
            >
              {name}
            </button>
          )}
          {online && (
            <span className="inline-flex items-center gap-2 font-mono text-label uppercase text-text-muted">
              <StatusMark shape="filled" className="text-acid" />
              {t("compare.online")}
            </span>
          )}
        </div>
      </td>
      <td className={`${ledgerCell} whitespace-nowrap font-mono text-label text-text-muted max-xl:order-2 ${origin === null ? "max-xl:hidden" : ""}`}>
        {origin === null ? "—" : new Intl.DateTimeFormat(language, { dateStyle: "short", timeStyle: "medium" }).format(new Date(origin.at))}
      </td>
      <td className={`${ledgerCell} text-small text-text max-xl:order-1 max-xl:basis-full`}>
        {origin === null ? (
          <span className="text-hot">{t("versions.damaged")}</span>
        ) : (
          <>
            <p className="[overflow-wrap:anywhere]">{origin.reason}</p>
            {origin.from !== null && <p className="text-label text-text-muted">{t("versions.from", { number: origin.from })}</p>}
            {origin.approvedBy !== null && <p className="text-label text-text-muted">{t("versions.approvedBy", { name: origin.approvedBy })}</p>}
          </>
        )}
      </td>
      <td className={`${ledgerCell} text-small text-text max-xl:order-3 xl:whitespace-nowrap ${origin === null ? "max-xl:hidden" : ""}`}>
        {origin?.by ?? "—"}
      </td>
    </tr>
  );
}
