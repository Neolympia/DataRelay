import { useCallback, useEffect, useState } from "react";
import { bootDone, bootStart, bootStep, markPlaces, markText, type MarkPlace } from "./booting";
import { useI18n } from "./i18n";
import { ScreenState } from "./StandaloneFrame";
import { Button } from "./Button";
import { useStill } from "./motion";

const stepEvery = 32;
const seenKey = "datarelay.bootSeen";

const placeColour: Record<MarkPlace["kind"], string> = { noise: "text-cyan", letter: "text-text", slash: "text-acid" };

// Over the page while it is first asked who is there, so the page reads its
// data underneath. Once in a tab: a reload, or the studio opened again in
// it, shows the page at once; so does a page kept still. A click or a key skips
// it once the studio has answered. While nothing answers it stays, on the whole name,
// and says so: the page asks again by itself every retryEvery seconds, and at once on
// a press of its button.
export function BootMark({
  answered,
  unreachable,
  retryEvery,
  onRetry,
  onDone,
}: {
  answered: boolean;
  unreachable: boolean;
  retryEvery: number;
  onRetry: () => void;
  onDone: () => void;
}) {
  const { t } = useI18n();
  const still = useStill();
  const [moving] = useState(() => !still && sessionStorage.getItem(seenKey) === null);
  const [state, setState] = useState(() => ({ mark: bootStart, places: markPlaces(bootStart, Math.random) }));
  const finish = useCallback(() => {
    sessionStorage.setItem(seenKey, "seen");
    onDone();
  }, [onDone]);
  const done = moving ? bootDone(state.mark) : answered;

  useEffect(() => {
    if (!moving || unreachable || done) {
      return;
    }
    const timer = window.setInterval(
      () =>
        setState((before) => {
          const mark = bootStep(before.mark, answered);
          return { mark, places: markPlaces(mark, Math.random) };
        }),
      stepEvery,
    );
    return () => window.clearInterval(timer);
  }, [moving, unreachable, answered, done]);

  useEffect(() => {
    if (done) {
      finish();
    }
  }, [done, finish]);

  useEffect(() => {
    if (!answered) {
      return;
    }
    window.addEventListener("pointerdown", finish);
    window.addEventListener("keydown", finish);
    return () => {
      window.removeEventListener("pointerdown", finish);
      window.removeEventListener("keydown", finish);
    };
  }, [answered, finish]);

  if (done) {
    return null;
  }
  // While nothing answers the noise stops on the whole name: nothing is under way.
  const places = unreachable ? markPlaces({ ...bootStart, spelt: markText.length }, Math.random) : state.places;
  return (
    <div className="fixed inset-0 z-50 flex flex-col items-center justify-center gap-6 bg-ground px-4">
      {(moving || unreachable) && (
        <p className="whitespace-pre font-display text-mark font-extrabold" aria-hidden="true" data-boot-mark>
          {places.map((place, index) => (
            <span key={index} className={placeColour[place.kind]}>
              {place.glyph}
            </span>
          ))}
        </p>
      )}
      {unreachable && (
        <div className="flex max-w-md flex-col items-center gap-4 text-center">
          <h1 className="font-display text-section-title font-bold uppercase text-text">{t("network.unreachableTitle")}</h1>
          <ScreenState shape="diamond" tone="text-hot">
            {t("network.unreachableState")}
          </ScreenState>
          <p className="text-text-muted">{t("network.unreachable")}</p>
          <p className="font-mono text-label text-text-dim">{t("network.retryEvery", { seconds: retryEvery })}</p>
          <Button type="button" look="primary" sign="again" onClick={onRetry}>
            {t("network.retryNow")}
          </Button>
        </div>
      )}
    </div>
  );
}
