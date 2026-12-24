import { useEffect, useMemo, useState } from "react";
import { studioFetch, type Outcome } from "../access";
import { useI18n } from "../i18n";
import type { Problem as Finding, TransactionCard } from "../transactions";
import { FindingList } from "../FindingList";
import { Loading } from "../Loading";
import { Button } from "../Button";
import { notice } from "../ui";
import { DeleteTransactionDialog } from "./DeleteTransactionDialog";
import { JsonEditor } from "./JsonEditor";
import type { Program } from "./model";
import { findingsByPlace } from "./outline";
import { ProgramHeader, type ProgramView } from "./ProgramHeader";
import { StepList } from "./StepList";
import type { ReadSignature } from "./signature";
import { programText, readProgramText } from "./text";
import { useUnsavedChanges } from "../route";
import { useSaveRefusal } from "../useRefusal";
import { Problem } from "../Problem";

type Props = {
  // The station's controller as the file names it, for the schema of the
  // JSON; its pieces come from the station's page (PiecesContext).
  controller: string | undefined;
  raw: object | null;
  card: TransactionCard | null;
  problems: Finding[];
  warnings: Finding[];
  // The transaction's own place in the station file, left out of the paths.
  within: string;

  // The read of the file after a change here has not arrived yet, so a
  // transaction missing from what the page holds may only be late.
  reading: boolean;

  // Null when this transaction can be read but not changed from here: no
  // right to edit, a configuration held in a single file, or a transaction
  // that only runs and has no place in the file any more.
  onSave: ((program: Program) => Promise<Outcome<unknown>>) | null;

  // Takes the transaction out of the station file; null where it cannot
  // be saved either.
  onDelete: (() => Promise<Outcome<unknown>>) | null;

  // What the database declares for a procedure, to fill an execute block;
  // used only where the program can be saved.
  readSignature: ReadSignature | null;
};

// Fetched once for the page's lifetime for each controller, or for none: they
// change only with the product. A controller the server does not have gets
// the schema that names no type. A fetch that failed is forgotten, so the
// next editor opened asks again.
const schemaRequests = new Map<string, Promise<object | null>>();

function transactionSchema(controller: string | undefined): Promise<object | null> {
  const key = controller ?? "";
  let request = schemaRequests.get(key);
  if (request === undefined) {
    request = studioFetch(controller === undefined ? "/api/schema/transaction" : `/api/schema/transaction?controller=${encodeURIComponent(controller)}`)
      .then((response) =>
        response.ok ? (response.json() as Promise<object>) : response.status === 404 && controller !== undefined ? transactionSchema(undefined) : null,
      )
      .catch(() => null)
      .then((schema) => {
        if (schema === null) {
          schemaRequests.delete(key);
        }
        return schema;
      });
    schemaRequests.set(key, request);
  }
  return request;
}

// Inside one transaction: its program as a list of steps or as the text of
// the station file.
// Saving writes the station's file and nothing more: what runs changes only
// when the station is applied, as a PLC's program changes only once
// downloaded.
export function TransactionProgramPage({ controller, raw, card, problems, warnings, within, reading, onSave, onDelete, readSignature }: Props) {
  const { t } = useI18n();
  const explain = useSaveRefusal();
  const saved = useMemo(() => (raw === null ? null : programText(raw)), [raw]);
  // The last text that read as a transaction; what is saved.
  const [program, setProgram] = useState<Program | null>(raw as Program | null);
  const [text, setText] = useState(saved ?? "");
  const [textError, setTextError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const [saveError, setSaveError] = useState<string | null>(null);
  const [deleting, setDeleting] = useState(false);
  const [removing, setRemoving] = useState(false);
  const [schema, setSchema] = useState<object | null>(null);
  // Both views show the same unsaved program: the list the last text that
  // read as a transaction, the JSON the text as typed.
  const [chosenView, setView] = useState<ProgramView>("list");
  // The JSON is a tool for writing the program: who cannot save it reads the
  // list, which says the same. The server still answers them with the file.
  const view: ProgramView = onSave === null ? "list" : chosenView;
  const placedProblems = useMemo(() => findingsByPlace(problems, within), [problems, within]);
  const placedWarnings = useMemo(() => findingsByPlace(warnings, within), [warnings, within]);

  // A transaction just created or renamed opens before the read of the file
  // that holds it has arrived, and is taken up when it does.
  if (program === null && raw !== null) {
    setProgram(raw);
    setText(saved ?? "");
  }

  // Compared in the file's own layout, so spaces and key order typed by
  // hand do not count as a change.
  const dirty = program !== null && programText(program) !== saved;
  // Text that does not read as a transaction never reaches the program, so
  // it counts on its own: it is work too. A save or a deletion moves the page
  // by itself once written, and must not ask about the changes it has just
  // written or chosen to drop.
  useUnsavedChanges((dirty || textError !== null) && !saving && !removing);

  // An answer for a controller the file named before is dropped.
  useEffect(() => {
    let current = true;
    void transactionSchema(controller).then((read) => {
      if (current) {
        setSchema(read);
      }
    });
    return () => {
      current = false;
    };
  }, [controller]);

  if (program === null || card === null) {
    return reading ? <Loading>{t("dashboard.loading")}</Loading> : <p className="text-text-dim">{t("tx.notFound")}</p>;
  }

  async function save() {
    setSaving(true);
    setSaveError(null);
    const outcome = await onSave!(program!);
    setSaving(false);
    if (!outcome.ok) {
      setSaveError(explain(outcome));
    }
  }

  async function drop(remove: () => Promise<Outcome<unknown>>) {
    setRemoving(true);
    const outcome = await remove();
    if (!outcome.ok) {
      setRemoving(false);
    }
    return outcome;
  }

  function edit(next: string) {
    setText(next);
    const reading = readProgramText(next);
    if (reading.program !== null) {
      setProgram(reading.program);
      setTextError(null);
    } else {
      setTextError(reading.error);
    }
  }

  // A change made in a form is written back as the text, in the file's
  // layout; text left half-typed in the JSON gives way to it.
  function change(next: Program) {
    setProgram(next);
    setText(programText(next));
    setTextError(null);
  }

  return (
    <div className="space-y-5">
      <ProgramHeader
        name={card.name}
        named={card.named}
        state={onSave === null ? "readOnly" : dirty || textError !== null ? "unsaved" : "saved"}
        view={view}
        onView={setView}
        onSave={onSave && (() => void save())}
        canSave={dirty && !saving && textError === null}
      />
      {deleting && onDelete && (
        <DeleteTransactionDialog name={card.name} named={card.named} onConfirm={() => drop(onDelete)} onClose={() => setDeleting(false)} />
      )}
      {saveError !== null && <Problem>{t("prog.saveFailed", { message: saveError })}</Problem>}
      {!dirty && problems.length > 0 && (
        <Problem>
          <FindingList
            heading={t("prog.problems", { count: problems.length })}
            items={view === "list" ? placedProblems.apart : problems}
            within={within}
            base={{ path: within, node: program }}
          />
        </Problem>
      )}
      {!dirty && warnings.length > 0 && (
        <FindingList
          className={notice}
          heading={t("prog.warnings", { count: warnings.length })}
          items={view === "list" ? placedWarnings.apart : warnings}
          within={within}
          base={{ path: within, node: program }}
        />
      )}
      {textError !== null && <Problem>{textError === "not-an-object" ? t("prog.jsonNotTransaction") : t("prog.jsonInvalid", { message: textError })}</Problem>}
      {view === "list" ? (
        <StepList
          program={program}
          problems={dirty ? new Map() : placedProblems.placed}
          warnings={dirty ? new Map() : placedWarnings.placed}
          within={within}
          readSignature={onSave === null ? null : readSignature}
          onChange={onSave === null ? null : change}
        />
      ) : (
        <JsonEditor value={text} schema={schema} onChange={edit} />
      )}
      {/* At the foot, apart from Save: removing the transaction is seldom what one came for. */}
      {onDelete && (
        <div className="border-t border-line pt-5">
          <Button type="button" look="secondary" sign="remove" className="min-h-11" onClick={() => setDeleting(true)}>
            {t("prog.delete")}
          </Button>
        </div>
      )}
    </div>
  );
}
