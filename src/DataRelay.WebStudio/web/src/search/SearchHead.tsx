import { useEffect, useState } from "react";
import { useI18n } from "../i18n";
import type { Key } from "../i18n/en";
import { StatusMark } from "../StatusMark";
import { iconButton } from "../ui";
import { currentName, decodeStep, startDecoding, type Named } from "./decoding";
import { deviceKey, progress, type Search, type SearchState } from "./search";
import { useStill } from "../motion";

const stateTexts: Record<SearchState, Key> = {
  Running: "search.state.running",
  Finished: "search.state.finished",
  Stopped: "search.state.stopped",
  Failed: "search.state.failed",
  OutOfTime: "search.state.outOfTime",
};

// The state's shape beside its word, so that it never rests on colour alone.
const stateMarks: Record<SearchState, { shape: "half" | "filled" | "hollow" | "diamond"; colour: string }> = {
  Running: { shape: "half", colour: "text-cyan" },
  Finished: { shape: "filled", colour: "text-acid" },
  Stopped: { shape: "hollow", colour: "text-text-dim" },
  Failed: { shape: "diamond", colour: "text-hot" },
  OutOfTime: { shape: "hollow", colour: "text-text-dim" },
};

const stepEvery = 70;

type Props = { search: Search | null; pieceName: (name: string) => string; onStop: () => void; onRepeat: () => void };

// The head of the search. Its height never changes while it works: the name
// and the line under it are one line each, cut where they do not fit. Its one
// action is a square sign, stop while it runs and play after, named for
// whoever cannot see it. On a phone the state takes a row of its own, so that
// it reads whole.
export function SearchHead({ search, pieceName, onStop, onRepeat }: Props) {
  const { t, language } = useI18n();
  const running = search?.state === "Running";
  const ended = search !== null && !running;
  const share = progress(search);
  const percent = new Intl.NumberFormat(language, { style: "percent", maximumFractionDigits: 0 }).format(share);
  const found: Named[] =
    search?.devices.map((device) => ({ key: deviceKey(device), name: device.model ?? device.name ?? t("search.device.unknownModel") })) ?? [];
  const trying = running && search.trying ? `${search.trying.address} · ${pieceName(search.trying.piece)}` : null;

  return (
    <section className="space-y-3 py-4" aria-labelledby="search-title">
      <h3 id="search-title" className="font-display text-section-title font-bold uppercase text-text">
        {t("search.title")}
      </h3>
      <div className="flex flex-wrap items-center gap-x-4 gap-y-3 sm:flex-nowrap sm:gap-6">
        <div className="min-w-0 basis-full sm:basis-auto sm:flex-1">
          {/* A search of its own for each: a new one starts from noise. */}
          <FoundName key={search?.started ?? ""} found={found} running={running} ended={ended} />
          <p className="flex h-lh items-center gap-2 font-mono text-label text-text-muted" data-search-line>
            {search && <StatusMark shape={stateMarks[search.state].shape} className={stateMarks[search.state].colour} />}
            <span className="min-w-0 truncate">{trying ?? (search ? t(stateTexts[search.state]) : "")}</span>
          </p>
        </div>
        {/* Once the search ends, the count takes the name's place. */}
        {!ended && (
          <div className="sm:text-right">
            <p className={`font-display text-figure font-bold tabular-nums ${found.length > 0 ? "text-acid" : "text-text"}`}>
              {new Intl.NumberFormat(language).format(found.length)}
            </p>
            <p className="mt-1 font-mono text-label uppercase text-text-muted">{t("search.found")}</p>
          </div>
        )}
        <button
          type="button"
          aria-label={running ? t("search.stop") : t("search.again")}
          title={running ? t("search.stop") : t("search.again")}
          disabled={search === null}
          onClick={running ? onStop : onRepeat}
          className={`${iconButton} ms-auto shrink-0 sm:ms-0`}
        >
          <svg viewBox="0 0 12 12" className="size-3 fill-current" aria-hidden="true">
            <path d={running ? "M0 0h12v12H0Z" : "M0 0 12 6 0 12Z"} />
          </svg>
        </button>
      </div>
      <div className="flex items-center gap-3">
        <div
          role="progressbar"
          aria-label={t("search.progress")}
          aria-valuemin={0}
          aria-valuemax={100}
          aria-valuenow={Math.round(share * 100)}
          className="h-1 flex-1 bg-plate"
        >
          <div className={`h-full ${running ? "bg-cyan" : "bg-text-dim"}`} style={{ width: `${share * 100}%` }} />
        </div>
        <span className={`min-w-[4ch] text-right font-mono text-label tabular-nums ${running ? "text-cyan" : "text-text-dim"}`}>{percent}</span>
      </div>
    </section>
  );
}

// Decoration for whoever sees it: the devices are in the tiles below, so a
// screen reader is spared the noise. While the search works each name found
// comes out of noise and settles in acid; once it ends the line says how many
// were found instead, so that the last name never reads as the device chosen.
function FoundName({ found, running, ended }: { found: Named[]; running: boolean; ended: boolean }) {
  const { t } = useI18n();
  const still = useStill();
  const moving = running && !still;
  // Opened on results that are already there, it deciphers none of them.
  const [decoding, setDecoding] = useState(() => startDecoding(running ? [] : found));
  useEffect(() => {
    if (!moving) {
      return;
    }
    const timer = window.setInterval(() => setDecoding((before) => decodeStep(before, found, Math.random)), stepEvery);
    return () => window.clearInterval(timer);
  }, [moving, found]);

  const line = "h-lh truncate font-display text-window-title font-bold uppercase";
  if (ended) {
    return (
      <p className={`${line} ${found.length > 0 ? "text-acid" : "text-text"}`} aria-hidden="true" data-search-name>
        {t("search.foundCount", { count: found.length })}
      </p>
    );
  }
  const current = currentName(decoding, found);
  const whole = moving ? (current?.name.slice(0, decoding.letters) ?? "") : (found.at(-1)?.name ?? "");
  const noise = moving ? decoding.noise : "";
  return (
    <p className={line} aria-hidden="true" data-search-name>
      <span className={noise === "" ? "text-acid" : "text-text"}>{whole}</span>
      <span className="text-cyan">{noise}</span>
    </p>
  );
}
