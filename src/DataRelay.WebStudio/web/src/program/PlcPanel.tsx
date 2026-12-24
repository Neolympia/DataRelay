import { type ReactNode, useEffect, useRef, useState } from "react";
import type { Refused } from "../access";
import { useI18n } from "../i18n";
import { plcs } from "../stations";
import { useRefusal } from "../useRefusal";
import { type Browsed, type Gathered, leavesOf, maxTags } from "./browse";
import { Glyph } from "../Glyph";
import { type Insert, InsertContext, type Receive, type Received } from "./nodeDrop";
import { PlcList } from "./PlcTree";
import { Told } from "./Told";

// The block a "+" appends to, named for the person. Fill gives a string's
// length, once found, to the block's rows of that node that have none, and
// says how many.
export type Target = { label: string; receive: Receive; fill: (address: string, maxLength: number) => number };

type Measured = { name: string; length: number; probes: number; filled: number };

type Said = { reading: true } | { refusal: Refused } | { gone: true } | { gathered: Gathered; received: Received } | { measured: Measured };

// The editor beside a panel of the saved stations' PLCs: a node goes into a
// block by dragging it onto a table or a tag field, or by its "+", which
// appends to the target. The panel opens with the editor and can be closed;
// while it is closed it asks the server nothing.
export function PlcSide({ target, children }: { target: Target | null; children: ReactNode }) {
  const { t } = useI18n();
  // Closed where it stands below the program, far from the tables it fills, and where a
  // touch cannot drag: the open block's + still reaches it.
  const [shown, setShown] = useState(() => !window.matchMedia("(width < 64rem)").matches);
  const [said, setSaid] = useState<Said | null>(null);
  const latestTarget = useRef(target);
  const drawn = useRef<(() => void)[]>([]);
  const delivered = useRef(Promise.resolve());
  // Every drawing releases the deliveries waiting for one; each delivery
  // sets what the panel says to a new object, so it is always followed by one.
  useEffect(() => {
    latestTarget.current = target;
    const waiting = drawn.current;
    drawn.current = [];
    waiting.forEach((resume) => resume());
  });

  // Leaves are gathered at once but handed over one answer at a time, each
  // after the page has drawn the change of the one before: two answers that
  // arrive together would otherwise both start from the same program, and
  // the second would undo the first.
  const insert: Insert = (item, receiver, gather) => {
    setSaid({ reading: true });
    const gathering = leavesOf(item, plcs.children, gather);
    // Its failure is handled when its turn comes, not as it happens.
    gathering.catch(() => undefined);
    const deliver = async () => {
      const gathered = await gathering;
      if ("ok" in gathered) {
        setSaid({ refusal: gathered });
        return;
      }
      const receive = receiver();
      const drawing = new Promise<void>((resume) => drawn.current.push(resume));
      setSaid(receive === null ? { gone: true } : { gathered, received: receive(gathered.leaves) });
      await drawing;
    };
    // A delivery that fails says nothing more than that the panel is no
    // longer reading, and the ones behind it still run.
    delivered.current = delivered.current.then(deliver).catch(() => setSaid(null));
  };
  const add = target === null ? null : (item: Browsed) => insert(item, () => latestTarget.current?.receive ?? null);
  // The rows filled are those of the block open when the PLC answers.
  const measure = async (item: Browsed) => {
    setSaid({ reading: true });
    const outcome = await plcs.length(item.station, item.node.address);
    if (!outcome.ok) {
      setSaid({ refusal: outcome });
      return null;
    }
    const { length, probes } = outcome.data;
    setSaid({ measured: { name: item.name, length, probes, filled: latestTarget.current?.fill(item.node.address, length) ?? 0 } });
    return length;
  };

  return (
    <InsertContext.Provider value={insert}>
      <div className="items-start gap-4 lg:flex">
        <div className="min-w-0 flex-1">{children}</div>
        <aside
          aria-label={t("plc.panel")}
          className={`mt-5 shrink-0 space-y-3 bg-plate p-3 lg:sticky lg:top-4 lg:mt-0 lg:max-h-[calc(100vh-2rem)] lg:overflow-y-auto ${shown ? "lg:w-80 xl:w-96" : ""}`}
        >
          <button
            type="button"
            aria-expanded={shown}
            className="-my-1 flex min-h-11 items-center gap-2 font-display text-block-title font-bold uppercase text-text hover:text-acid"
            onClick={() => setShown(!shown)}
          >
            <Glyph name={shown ? "down" : "closed"} className="h-3 w-3" />
            {t("plc.panel")}
          </button>
          {shown && (
            <>
              <p className="text-label text-text-muted">{target === null ? t("plc.noTarget") : t("plc.target", { block: target.label })}</p>
              {said && <SaidLine said={said} />}
              <PlcList tools={{ add, measure }} />
            </>
          )}
        </aside>
      </div>
    </InsertContext.Provider>
  );
}

function SaidLine({ said }: { said: Said }) {
  const { t } = useI18n();
  const explain = useRefusal();
  if ("reading" in said) {
    return <p className="text-label text-text-muted">{t("plc.reading")}</p>;
  }
  if ("refusal" in said) {
    return (
      <Told tone="failed" role="status">
        {explain(said.refusal)}
      </Told>
    );
  }
  if ("measured" in said) {
    const { name, length, probes, filled } = said.measured;
    return (
      <Told tone="done" role="status">
        {[t("plc.length.found", { name, length, probes }), filled > 0 ? t("plc.length.filled", { count: filled }) : null]
          .filter((part) => part !== null)
          .join(" · ")}
      </Told>
    );
  }
  if ("gone" in said) {
    return (
      <Told tone="partial" role="status">
        {t("plc.gone")}
      </Told>
    );
  }
  const { gathered, received } = said;
  if (received === "onlyOne") {
    return (
      <Told tone="partial" role="status">
        {t("plc.onlyOne")}
      </Told>
    );
  }
  const parts = [
    t("plc.added", { count: received.added }),
    received.present > 0 ? t("plc.present", { count: received.present }) : null,
    gathered.unknown > 0 ? t("plc.unknownLeft", { count: gathered.unknown }) : null,
    gathered.cut || received.cut ? t("plc.cut", { count: maxTags }) : null,
  ].filter((part) => part !== null);
  return (
    <Told tone={parts.length === 1 && received.added > 0 ? "done" : "partial"} role="status">
      {parts.join(" · ")}
    </Told>
  );
}
