import { useState, type FormEvent } from "react";
import type { Refused } from "../access";
import type { Catalog } from "../catalog";
import { Glyph } from "../Glyph";
import { useI18n } from "../i18n";
import { pieceText } from "../pieceLabel";
import { field, fieldLabel, iconButton } from "../ui";
import { OpenSign } from "../OpenSign";
import { Problem } from "../Problem";
import { StatusMark } from "../StatusMark";
import { useRefusal } from "../useRefusal";
import { waitingRanges, type SearchSource } from "./search";
import type { SearchInUse } from "./useSearch";

type Props = { known: Catalog | null | undefined; inUse: SearchInUse; pieceName: (name: string) => string };

const square = `${iconButton} font-mono`;

// Where the search looks, one row each, the ranges that wait for the next
// search included, and below them what a search may be asked. The devices
// come first, so the sources stand under them in one line that opens; a source
// that cannot be used opens it by itself, once, when it appears.
export function SearchSources({ known, inUse, pieceName }: Props) {
  const { t, language } = useI18n();
  const { search, ranges } = inUse;
  const shown = search?.sources.filter((source) => source.kind !== "Range" || ranges.includes(source.name)) ?? [];
  const asked = known?.probes.flatMap((probe) => probe.fields.map((each) => ({ probe: probe.name, ...each }))) ?? [];
  const waiting = waitingRanges(inUse);
  const blocked = shown.filter((source) => source.obstacle !== null).map((source) => `${source.kind} ${source.name}`);
  const [open, setOpen] = useState(blocked.length > 0);
  const [seen, setSeen] = useState(blocked);
  if (blocked.some((each) => !seen.includes(each))) {
    setSeen(blocked);
    setOpen(true);
  }
  // A search that ended with nowhere to look says so, instead of a count of none.
  const nowhere = search !== null && search.state !== "Running" && shown.length + waiting.length === 0;
  const summary = [
    t("search.sources.title"),
    nowhere ? t("search.sources.none") : new Intl.NumberFormat(language).format(shown.length + waiting.length),
    ...(blocked.length > 0 ? [t("search.sources.notActive", { count: blocked.length })] : []),
  ].join(" · ");

  return (
    <div className="pt-5">
      <button
        type="button"
        aria-expanded={open}
        aria-controls="search-sources"
        onClick={() => setOpen(!open)}
        className="flex min-h-11 w-full items-center gap-3 border-t border-line text-left font-mono text-label uppercase text-text-muted hover:text-text"
      >
        <OpenSign open={open} />
        {(blocked.length > 0 || nowhere) && <StatusMark shape="warn" className="text-warn" />}
        <span>{summary}</span>
      </button>
      <div id="search-sources" hidden={!open}>
        <ul className="border-t border-line">
          {shown.map((source) => (
            <SourceRow
              key={`${source.kind} ${source.name} ${source.interface}`}
              source={source}
              running={search?.state === "Running"}
              pieceName={pieceName}
              onRemove={() => inUse.removeRange(source.name)}
            />
          ))}
          {waiting.map((name) => (
            <Row key={name} shape="hollow" name={name} what={t("search.source.range")} result={t("search.source.waiting")}>
              <RemoveRange onRemove={() => inUse.removeRange(name)} />
            </Row>
          ))}
        </ul>
        <div className="flex flex-wrap items-end justify-between gap-3 pt-3">
          <AddRange onAdd={inUse.addRange} />
          {asked.map((each) => (
            <label key={`${each.probe}.${each.key}`} className={fieldLabel} title={each.hint === null ? undefined : pieceText(t, each.hint)}>
              <span className="block">{pieceText(t, each.label)}</span>
              <input
                className={`${field} min-h-11 max-w-48 font-mono text-label`}
                value={inUse.fields[each.probe]?.[each.key] ?? each.unset}
                onChange={(event) => inUse.setField(each.probe, each.key, event.target.value)}
                autoComplete="off"
                spellCheck={false}
              />
            </label>
          ))}
        </div>
      </div>
    </div>
  );
}

function SourceRow({
  source,
  running,
  pieceName,
  onRemove,
}: {
  source: SearchSource;
  running: boolean;
  pieceName: (name: string) => string;
  onRemove: () => void;
}) {
  const { t } = useI18n();
  const [explained, setExplained] = useState(false);

  if (source.obstacle !== null) {
    const obstacle = source.obstacle;
    return (
      <Row
        shape="warn"
        name={pieceName(source.name)}
        what={t("search.source.link")}
        result={t("search.source.off", { reason: pieceText(t, obstacle.label) })}
        below={explained ? pieceText(t, obstacle.code) : null}
      >
        <button type="button" className={square} aria-label={t("search.source.why")} aria-expanded={explained} onClick={() => setExplained(!explained)}>
          ?
        </button>
      </Row>
    );
  }

  // Neighbours are never all gone through: they are named by the others.
  const counted = source.kind !== "Neighbours";
  const through = counted ? source.done === source.total : !running;
  const result = !counted
    ? t("search.source.found", { count: source.found })
    : through
      ? t("search.source.done", { count: source.found })
      : t("search.source.going", { done: source.done, total: source.total, count: source.found });
  return (
    <Row shape={through ? "full" : running ? "half" : "hollow"} name={nameOf()} what={whatOf()} result={result}>
      {source.kind === "Range" && <RemoveRange onRemove={onRemove} />}
    </Row>
  );

  function nameOf() {
    return source.kind === "Neighbours" ? t("search.source.neighbours") : source.kind === "Link" ? pieceName(source.name) : source.name;
  }

  function whatOf() {
    switch (source.kind) {
      case "Network":
        return source.interface === null ? t("search.source.network") : t("search.source.networkOn", { interface: source.interface });
      case "Range":
        return t("search.source.range");
      case "Neighbours":
        return t("search.source.neighboursWhat");
      case "Link":
        return t("search.source.link");
    }
  }
}

// The state's shape, so that it never rests on colour alone.
const marks = {
  full: { shape: "filled", colour: "text-acid" },
  half: { shape: "half", colour: "text-cyan" },
  hollow: { shape: "hollow", colour: "text-text-dim" },
  warn: { shape: "warn", colour: "text-warn" },
} as const;

type RowProps = { shape: "full" | "half" | "hollow" | "warn"; name: string; what: string; result: string; below?: string | null; children?: React.ReactNode };

function Row({ shape, name, what, result, below = null, children }: RowProps) {
  const warn = shape === "warn";
  return (
    <li className="border-b border-line py-2">
      <div className="flex min-h-11 items-center gap-3.5">
        <StatusMark shape={marks[shape].shape} className={marks[shape].colour} />
        <div className="flex min-w-0 flex-1 flex-wrap items-center justify-between gap-x-4 gap-y-1">
          <div className="min-w-0">
            <p className={`truncate font-mono text-row ${warn ? "text-warn" : "text-text"}`}>{name}</p>
            <p className="text-row text-text-muted">{what}</p>
          </div>
          <p className={`font-mono text-label uppercase ${warn ? "border border-warn bg-ground px-2 py-1 text-warn" : "text-text-muted"}`}>{result}</p>
        </div>
        {children}
      </div>
      {below !== null && <p className="pb-1 pl-6.5 text-small text-text-muted">{below}</p>}
    </li>
  );
}

function RemoveRange({ onRemove }: { onRemove: () => void }) {
  const { t } = useI18n();
  return (
    <button type="button" className={square} aria-label={t("search.removeRange")} onClick={onRemove}>
      ×
    </button>
  );
}

const dashed =
  "inline-flex min-h-11 items-center gap-2 border border-dashed border-line px-3.5 font-mono text-label uppercase text-text-muted hover:border-acid hover:text-acid disabled:border-line disabled:text-text-dim";

// A range the server refuses, backwards or too wide, is said under the fields it was typed in.
function AddRange({ onAdd }: { onAdd: (first: string, last: string) => Promise<Refused | null> }) {
  const { t } = useI18n();
  const explain = useRefusal();
  const [refused, setRefused] = useState<Refused | null>(null);
  const [open, setOpen] = useState(false);
  const [first, setFirst] = useState("");
  const [last, setLast] = useState("");
  const [busy, setBusy] = useState(false);

  async function add(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    const refusal = await onAdd(first.trim(), last.trim());
    setBusy(false);
    setRefused(refusal);
    if (refusal === null) {
      setOpen(false);
      setFirst("");
      setLast("");
    }
  }

  if (!open) {
    return (
      <button type="button" className={dashed} onClick={() => setOpen(true)}>
        <Glyph name="add" className="h-4 w-4" />
        {t("search.addRange")}
      </button>
    );
  }
  const ends = [
    { label: t("search.rangeFirst"), value: first, set: setFirst },
    { label: t("search.rangeLast"), value: last, set: setLast },
  ];
  return (
    <form className="space-y-2" onSubmit={(event) => void add(event)}>
      <div className="flex flex-wrap items-end gap-2">
        {ends.map((end, at) => (
          <label key={end.label} className={fieldLabel}>
            <span className="block">{end.label}</span>
            <input
              className={`${field} min-h-11 max-w-44 font-mono text-label`}
              value={end.value}
              onChange={(event) => end.set(event.target.value)}
              autoFocus={at === 0}
              spellCheck={false}
            />
          </label>
        ))}
        <button type="submit" className={dashed} disabled={busy || first.trim() === "" || last.trim() === ""}>
          <Glyph name="add" className="h-4 w-4" />
          {t("search.rangeAdd")}
        </button>
      </div>
      {refused && <Problem>{explain(refused)}</Problem>}
    </form>
  );
}
