import { useI18n } from "./i18n";

type Props = { loaded: boolean; connected: number; total: number; attention: number; failures: number; online: boolean };

// The stations page's title and what the whole plant is doing, large enough to
// read from beside the machine. Nothing is shown before it is known: zeros and
// "offline" at this size would read as an alarm while the page is loading. With no
// station, only the engine link: 0/0 and no failed run say nothing at this size.
export function StationsHeading({ loaded, connected, total, attention, failures, online }: Props) {
  const { language, t } = useI18n();
  const number = new Intl.NumberFormat(language);
  const figure = (value: string, label: string, tone = "") => (
    <div className="flex flex-col-reverse sm:text-right">
      <dt className="mt-1 font-mono text-label text-text-muted">{label}</dt>
      <dd className={`font-display text-figure font-bold uppercase tabular-nums ${tone}`}>{value}</dd>
    </div>
  );

  return (
    <div className="flex flex-wrap items-end justify-between gap-x-8 gap-y-3">
      <h2 className="font-display text-display font-extrabold uppercase">{t("nav.stations")}</h2>
      {loaded && (
        <dl className="grid grid-cols-2 items-end gap-x-7 gap-y-2 sm:flex sm:flex-wrap">
          {total > 0 &&
            figure(`${number.format(connected)}/${number.format(total)}`, t("dashboard.connected", { count: total }), connected > 0 ? "text-acid" : "")}
          {attention > 0 && figure(number.format(attention), t("dashboard.needAttention", { count: attention }), "text-hot")}
          {total > 0 && figure(number.format(failures), t("dashboard.failedRunsLabel", { count: failures }), failures > 0 ? "text-hot" : "")}
          {figure(
            online ? t("dashboard.live") : t("dashboard.offline"),
            online ? t("dashboard.engineLink") : t("dashboard.reconnecting"),
            online ? "" : "text-cyan",
          )}
        </dl>
      )}
    </div>
  );
}
