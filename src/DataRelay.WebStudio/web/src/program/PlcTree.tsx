import { useEffect, useState } from "react";
import type { Refused } from "../access";
import { useI18n } from "../i18n";
import { plcs } from "../stations";
import { StatusMark } from "../StatusMark";
import { useRefusal } from "../useRefusal";
import { type Browsed, childOf, lengthUnknown, type PlcChildren, type PlcEntry, type PlcState, plcStateTexts } from "./browse";
import { Glyph } from "../Glyph";
import { dragNode } from "./nodeDrop";
import { usePieces } from "./pieces";
import { Told } from "./Told";
import { caption } from "../ui";

// What a node's row can do: go into the target block, when there is one,
// and ask the PLC for a string's length, which comes back once found.
type Tools = { add: ((item: Browsed) => void) | null; measure: (item: Browsed) => Promise<number | null> };

// How often an open panel asks again which PLCs DataRelay reaches. Fixed
// here: the server's check takes at most two seconds a PLC, all at once, so
// ten seconds keeps the dots current without a stream of connections; making
// it a setting would need the studio to serve it.
const checkEvery = 10_000;

const marks = {
  Reachable: { shape: "filled", colour: "text-acid" },
  // Here it only means the tags cannot be browsed: pink stays with the station that needs somebody.
  Unreachable: { shape: "diamond", colour: "text-text-dim" },
  NoLink: { shape: "hollow", colour: "text-text-dim" },
  NotBrowsable: { shape: "hollow", colour: "text-text-dim" },
} as const satisfies Record<PlcState, unknown>;

// A check that fails keeps the list it had, and the levels open in it,
// saying why above it: one lost answer should not close the tree.
export function PlcList({ tools }: { tools: Tools }) {
  const { t } = useI18n();
  const explain = useRefusal();
  const [list, setList] = useState<PlcEntry[] | null>(null);
  const [refusal, setRefusal] = useState<Refused | null>(null);

  useEffect(() => {
    let live = true;
    const check = () =>
      void plcs.list().then((outcome) => {
        if (!live) {
          return;
        }
        if (outcome.ok) {
          setList(outcome.data.plcs);
          setRefusal(null);
        } else {
          setRefusal(outcome);
        }
      });
    check();
    const timer = window.setInterval(check, checkEvery);
    return () => {
      live = false;
      window.clearInterval(timer);
    };
  }, []);

  const failed = refusal && <Told tone="failed">{explain(refusal)}</Told>;
  if (list === null) {
    return failed || <p className={caption}>{t("plc.reading")}</p>;
  }
  if (list.length === 0) {
    return failed || <p className={caption}>{t("plc.none")}</p>;
  }
  return (
    <ul className="divide-y divide-line border-y border-line">
      {failed && <li className="py-2">{failed}</li>}
      {list.map((plc) => (
        <PlcRow key={plc.id} plc={plc} tools={tools} />
      ))}
    </ul>
  );
}

// A PLC that DataRelay does not reach does not open: there would be nothing
// to show but the same refusal.
function PlcRow({ plc, tools }: { plc: PlcEntry; tools: Tools }) {
  const { t } = useI18n();
  const [open, setOpen] = useState(false);
  const reachable = plc.state === "Reachable";
  const { shape, colour } = marks[plc.state];
  return (
    <li>
      <button
        type="button"
        aria-expanded={reachable ? open : undefined}
        disabled={!reachable}
        className={`flex min-h-11 w-full items-center gap-2 text-left text-small font-semibold ${reachable ? "text-text hover:text-acid" : "text-text-muted"}`}
        onClick={() => setOpen(!open)}
      >
        {reachable ? (
          <Glyph name={open ? "down" : "closed"} className={`h-3 w-3 ${open ? "text-acid" : "text-text-dim"}`} />
        ) : (
          <span className="w-3 shrink-0" />
        )}
        <span className="min-w-0 flex-1 truncate" title={plc.endpoint ?? undefined}>
          {plc.name ?? plc.id}
        </span>
        <StatusMark shape={shape} className={colour} />
        <span className="shrink-0 font-mono text-label font-normal uppercase text-text-muted">{t(plcStateTexts[plc.state])}</span>
      </button>
      {reachable && open && <Level station={plc.id} parent={null} tools={tools} />}
    </li>
  );
}

type LevelState = { loading: true } | { children: PlcChildren } | { refusal: Refused };

// One level of a PLC's tree, asked for when it opens and forgotten when it
// closes, so opening it again shows the PLC as it is now.
function Level({ station, parent, tools }: { station: string; parent: Browsed | null; tools: Tools }) {
  const { t } = useI18n();
  const explain = useRefusal();
  const [state, setState] = useState<LevelState>({ loading: true });

  useEffect(() => {
    let live = true;
    void plcs.children(station, parent?.node.address ?? null).then((outcome) => {
      if (live) {
        setState(outcome.ok ? { children: outcome.data } : { refusal: outcome });
      }
    });
    return () => {
      live = false;
    };
  }, [station, parent?.node.address]);

  const body =
    "loading" in state ? (
      <p className={caption}>{t("plc.reading")}</p>
    ) : "refusal" in state ? (
      <Told tone="failed">{explain(state.refusal)}</Told>
    ) : (
      <>
        {state.children.nodes.length === 0 && <p className={caption}>{t("plc.empty")}</p>}
        <ul>
          {state.children.nodes.map((node) => (
            <NodeRow key={node.address} item={parent === null ? { station, node, name: node.name } : childOf(parent, node)} tools={tools} />
          ))}
        </ul>
        {state.children.truncated && <Told tone="partial">{t("plc.truncated", { count: state.children.nodes.length })}</Told>}
      </>
    );
  return <div className="mb-1 ml-[5px] border-l border-line pl-1.5">{body}</div>;
}

// A node's row: it opens when it has children, and goes into a block when it
// or something below it has a type DataRelay can pass. The name is a plain
// text to drag by, with the opening on its own arrow: Firefox starts no drag
// from a button inside a draggable element. A string without a length shows
// String[?], which asks the PLC for it; once found, the node goes into
// blocks with it.
function NodeRow({ item: given, tools }: { item: Browsed; tools: Tools }) {
  const pieces = usePieces();
  const { t } = useI18n();
  const [open, setOpen] = useState(false);
  const [found, setFound] = useState<number | null>(null);
  const [asking, setAsking] = useState(false);
  const item = found === null ? given : { ...given, node: { ...given.node, maxLength: found } };
  const { node } = item;
  const { add } = tools;
  const insertable = node.type !== null || node.expandable;
  const type =
    node.kind === "Array" ? `${node.typeName} × ${node.elements ?? "?"}` : node.maxLength !== null ? `${node.typeName}[${node.maxLength}]` : node.typeName;
  const ask = () => {
    setAsking(true);
    void tools.measure(item).then((length) => {
      setAsking(false);
      setFound(length);
    });
  };
  return (
    <li>
      <div
        draggable={insertable}
        onDragStart={(event) => dragNode(event, item)}
        className={`flex min-h-8 items-center gap-1.5 pl-1 font-mono text-label finger:min-h-11 ${insertable ? "cursor-grab hover:bg-plate-raised" : ""}`}
        title={item.name}
      >
        {node.expandable ? (
          <button
            type="button"
            aria-expanded={open}
            aria-label={node.name}
            className={`-mx-1 inline-flex min-h-8 w-5 shrink-0 items-center justify-center finger:min-h-11 ${open ? "text-acid" : "text-text-dim hover:text-text"}`}
            onClick={() => setOpen(!open)}
          >
            <Glyph name={open ? "down" : "closed"} className="h-3 w-3" />
          </button>
        ) : (
          <span className="w-3 shrink-0" />
        )}
        <span className="min-w-0 flex-1 truncate text-text">{node.name}</span>
        {lengthUnknown(node, pieces) ? (
          <button
            type="button"
            className="shrink-0 text-text underline decoration-dashed underline-offset-2 hover:text-acid disabled:opacity-40"
            aria-label={t("plc.length.find", { name: item.name })}
            title={t("plc.length.explain")}
            disabled={asking}
            onClick={ask}
          >
            {`${node.typeName}[${asking ? "…" : "?"}]`}
          </button>
        ) : (
          <span
            className={`shrink-0 ${node.type === null && !node.expandable ? "italic text-warn" : "text-text-muted"}`}
            title={node.type === null && !node.expandable ? t("plc.unknownType", { type: node.typeName }) : undefined}
          >
            {type}
          </span>
        )}
        <button
          type="button"
          className="inline-flex min-h-8 w-8 shrink-0 items-center justify-center text-text-muted enabled:hover:text-acid disabled:opacity-40 finger:min-h-11 finger:w-11"
          aria-label={t("plc.add", { name: item.name })}
          title={add === null ? t("plc.noTarget") : t("plc.add", { name: item.name })}
          disabled={add === null || !insertable}
          onClick={() => add?.(item)}
        >
          <Glyph name="add" className="h-3 w-3" />
        </button>
      </div>
      {open && <Level station={item.station} parent={item} tools={tools} />}
    </li>
  );
}
