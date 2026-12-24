import { useState } from "react";
import { list } from "../format";
import { useI18n } from "../i18n";
import { Button } from "../Button";
import { note, notice } from "../ui";
import { useConfirm } from "../useConfirm";
import { useRefusal } from "../useRefusal";
import type { Linked } from "./link";
import { type Execute, type ReadSignature, withSignature } from "./signature";
import { Problem } from "../Problem";

// Fills the block from what the database declares, asking first when a link
// would go. What happened stays below the button until the next read.
export function SignatureButton({ execute, read, onChange }: { execute: Execute; read: ReadSignature; onChange: (execute: Execute) => void }) {
  const { language, t } = useI18n();
  const explain = useRefusal();
  const [reading, setReading] = useState(false);
  const [said, setSaid] = useState<Said | null>(null);
  const [ask, asking] = useConfirm();
  const procedure = execute.procedureName?.trim() ?? "";

  const fill = async () => {
    setReading(true);
    setSaid(null);
    const outcome = await read(procedure);
    setReading(false);
    if (!outcome.ok) {
      setSaid({ refused: explain(outcome) });
      return;
    }

    const filled = withSignature(execute, outcome.data.parameters);
    const take = () => {
      onChange(filled.execute);
      setSaid(
        filled.unsupported.length > 0
          ? {
              look: notice,
              text: t("prog.signature.unsupported", {
                names: list(
                  filled.unsupported.map((parameter) => parameter.name),
                  language,
                ),
              }),
            }
          : { look: note, text: t("prog.signature.filled", { count: outcome.data.parameters.length }) },
      );
    };
    if (filled.lost.length === 0) {
      take();
      return;
    }
    ask(
      {
        title: t("prog.signature.lostTitle"),
        consequence: t("prog.signature.lostConsequence", { names: list(filled.lost, language) }),
        confirm: t("prog.signature.use"),
        sign: "execute",
      },
      take,
    );
  };

  return (
    <div className="flex flex-col gap-1 self-end">
      <Button type="button" look="secondary" sign="execute" disabled={reading || procedure === ""} onClick={() => void fill()}>
        {reading ? t("prog.signature.reading") : t("prog.signature.read")}
      </Button>
      {said && <SaidLine said={said} />}
      {asking}
    </div>
  );
}

// What a press of a button said: a refusal is an alert, anything else a status.
type Said = { look: string; text: string } | { refused: string };

function SaidLine({ said }: { said: Said }) {
  return "refused" in said ? (
    <Problem>{said.refused}</Problem>
  ) : (
    <p role="status" className={said.look}>
      {said.text}
    </p>
  );
}

// Links the block's rows to the data of their names, asking first when a
// link the block had would change. How many rows are linked, and how many
// are still to link, stays below the button until the next press.
export function LinkButton<T>({ link, onChange }: { link: () => Linked<T>; onChange: (block: T) => void }) {
  const { language, t } = useI18n();
  const [said, setSaid] = useState<{ look: string; text: string } | null>(null);
  const [ask, asking] = useConfirm();

  const linkAll = () => {
    const linked = link();
    const take = () => {
      onChange(linked.block);
      setSaid(
        linked.unknownKeys !== null
          ? { look: notice, text: t("prog.link.unknownKeys", { packet: linked.unknownKeys }) }
          : { look: linked.toLink > 0 ? notice : note, text: t("prog.link.done", { linked: linked.linked, toLink: linked.toLink }) },
      );
    };
    if (linked.changed.length === 0) {
      take();
      return;
    }
    // Linking replaces links, it does not take them away: the question is asked plainly.
    ask(
      {
        title: t("prog.link.title"),
        consequence: t("prog.link.consequence", { names: list(linked.changed, language) }),
        confirm: t("prog.link.button"),
        sign: "link",
        danger: false,
      },
      take,
    );
  };

  return (
    <div className="flex flex-col gap-1 self-end">
      <Button type="button" look="secondary" sign="link" onClick={linkAll}>
        {t("prog.link.button")}
      </Button>
      {said && (
        <p role="status" className={said.look}>
          {said.text}
        </p>
      )}
      {asking}
    </div>
  );
}
