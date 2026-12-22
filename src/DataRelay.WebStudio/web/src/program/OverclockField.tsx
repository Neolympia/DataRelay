import { useId } from "react";
import { useI18n } from "../i18n";
import type { Program } from "./model";
import { firstInterval, intervalsShown, readsPerSecond, withOverclock } from "./overclock";
import { usePieces } from "./pieces";
import { Switch } from "../Switch";
import { choice } from "../ui";

type Props = { program: Program; onChange: (program: Program) => void };

// Below the start condition, since it changes how that condition is watched:
// a switch, the interval, and while it is on the stripes and what it costs.
// The cost is the mechanism's, never a measure: nothing here has been timed
// on a real PLC. The intervals are those the station's protocol offers:
// with none, or while they are unknown, there is nothing to switch on, and a
// program that holds one anyway still shows it, to be switched off.
export function OverclockField({ program, onChange }: Props) {
  const { t } = useI18n();
  const heading = useId();
  const { overclockIntervals } = usePieces();
  const interval = program.overclock ?? null;
  const on = interval !== null;
  const start = firstInterval(overclockIntervals ?? []);

  if (!on && start === null) {
    return null;
  }

  return (
    <section aria-labelledby={heading} className="mt-4 border-t border-line pt-3">
      <div className="flex flex-wrap items-center gap-x-5 gap-y-2">
        <Switch on={on} id={heading} onChange={() => onChange(withOverclock(program, on ? null : start))}>
          {t("field.Overclock")}
        </Switch>
        {on && (
          <div role="radiogroup" aria-label={t("overclock.interval")} className="flex">
            {intervalsShown(overclockIntervals, interval).map((each) => (
              <label key={each} className={choice}>
                <input type="radio" className="sr-only" name={heading} checked={interval === each} onChange={() => onChange(withOverclock(program, each))} />
                {t("overclock.ms", { interval: each })}
              </label>
            ))}
          </div>
        )}
      </div>

      {on ? (
        <div className="mt-3">
          <div className="overclock-band" aria-hidden="true" />
          <div className="space-y-2 pt-3">
            <p className="font-display text-block-title font-bold uppercase text-acid">{t("overclock.power")}</p>
            <p className="font-mono text-small text-text">{t("overclock.reads", { count: readsPerSecond(interval) })}</p>
            <ul className="max-w-[68ch] list-disc space-y-1 pl-5 text-small text-text-muted marker:text-acid">
              <li>{t("overclock.instead", { interval })}</li>
              <li>{t("overclock.atRest")}</li>
              <li>{t("overclock.hold", { interval })}</li>
              <li>{t("overclock.noGain", { interval })}</li>
            </ul>
          </div>
        </div>
      ) : (
        <p className="max-w-[68ch] text-small text-text-muted">{t("overclock.off")}</p>
      )}
    </section>
  );
}
