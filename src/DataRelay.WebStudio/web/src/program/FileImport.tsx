import { type ChangeEvent, useMemo, useRef, useState } from "react";
import type { ControllerImport, ImportedRows, ImportFile } from "../../../../DataRelay.Engine/Pieces/ControllerPage";
import { list } from "../format";
import { useI18n } from "../i18n";
import { Button } from "../Button";
import { field, fieldLabel, note, notice } from "../ui";
import { type Leaf, maxTags, withLeaves } from "./browse";
import type { Tag } from "./model";
import { usePieces } from "./pieces";
import { Problem } from "../Problem";

// Far above any file of a controller's tool. A wrong file stops here instead
// of filling the browser's memory.
const largestFile = 16 * 1024 * 1024;

// A table of tags takes the tags of a file the station's controller reads,
// such as the source its tool writes for the PLC's blocks. The file is read
// here in the browser by the controller's script: it may hold the PLC's whole
// program, and nothing goes to the server but the rows, once the program is
// saved, validated there as if typed. Offered only when the controller reads
// such files.
export function FileImport<T extends Tag>(props: { writing: boolean; room: number; rows: T[]; row: (leaf: Leaf) => T; onChange: (rows: T[]) => void }) {
  const { page, types } = usePieces();
  return page?.import && types ? <Importing {...props} reader={page.import} types={types.map((type) => type.name)} /> : null;
}

function Importing<T extends Tag>({
  writing,
  room,
  rows,
  row,
  onChange,
  reader,
  types,
}: {
  writing: boolean;
  room: number;
  rows: T[];
  row: (leaf: Leaf) => T;
  onChange: (rows: T[]) => void;
  reader: ControllerImport;
  types: string[];
}) {
  const { language, t } = useI18n();
  const { mostElements } = usePieces();
  const input = useRef<HTMLInputElement>(null);
  const [file, setFile] = useState<ImportFile | null>(null);
  const [part, setPart] = useState("");
  const [refused, setRefused] = useState<string | null>(null);
  const [said, setSaid] = useState<{ look: string; text: string } | null>(null);

  const take = async (event: ChangeEvent<HTMLInputElement>) => {
    const chosen = event.target.files?.[0];
    // The same file chosen again, after correcting it, is a new choice.
    event.target.value = "";
    if (!chosen) {
      return;
    }
    setFile(null);
    setSaid(null);
    setPart("");
    if (chosen.size > largestFile) {
      setRefused(t("prog.import.tooLarge"));
      return;
    }
    let read: ReturnType<ControllerImport["read"]>;
    try {
      read = reader.read(await chosen.text(), types);
    } catch {
      // A file the browser could not hand over, or a fault in the
      // controller's script: refused, rather than a choice that does nothing.
      setRefused(t("prog.import.failed"));
      return;
    }
    if ("unreadableAt" in read) {
      setRefused(t("prog.import.unreadable", { line: read.unreadableAt }));
    } else if (read.parts.length === 0) {
      setRefused(t("prog.import.empty"));
    } else {
      setRefused(null);
      setFile(read);
    }
  };

  // A walk may look at many members: once for each choice, not each render.
  // Its fault is refused as the reading's is: thrown here it would take the
  // page down, and the unsaved program with it.
  const walked = useMemo(() => {
    try {
      return file === null ? null : file.rows(part === "" ? file.parts : [part], { writing, limit: maxTags, mostElements });
    } catch {
      return "failed";
    }
  }, [file, part, writing, mostElements]);
  const found = walked === "failed" ? null : walked;
  const problem = walked === "failed" ? t("prog.import.failed") : refused;
  const appended =
    found === null
      ? null
      : withLeaves(
          rows,
          found.rows.map(({ name, ...node }) => ({ name, node })),
          row,
          room,
        );
  const cut = found?.cut === true || appended?.cut === true;
  const leftOut = (found: ImportedRows): string[] => [
    ...(found.hidden > 0 ? [t("prog.import.hidden", { count: found.hidden })] : []),
    ...(found.readOnly > 0 ? [t("prog.import.readOnly", { count: found.readOnly })] : []),
    ...(found.unknownTypes.length > 0 ? [t("prog.import.unknownTypes", { types: list(found.unknownTypes, language) })] : []),
    ...(found.missingTypes.length > 0 ? [t("prog.import.missingTypes", { types: list(found.missingTypes, language) })] : []),
    ...(cut ? [t("plc.cut", { count: maxTags })] : []),
  ];
  const counted = (done: { added: number; present: number }, key: "plc.added" | "prog.import.rows"): string[] => [
    t(key, { count: done.added }),
    ...(done.present > 0 ? [t("plc.present", { count: done.present })] : []),
  ];

  const add = () => {
    if (found === null || appended === null) {
      return;
    }
    onChange(appended.rows);
    const left = leftOut(found);
    setSaid({ look: left.length > 0 ? notice : note, text: [...counted(appended, "plc.added"), ...left].join(" · ") });
    setFile(null);
  };

  // Its button stands in the row of the table it fills; what it says and asks goes below, across.
  return (
    <>
      <input ref={input} type="file" accept={reader.accept} aria-label={t("prog.import.file")} className="hidden" onChange={(event) => void take(event)} />
      <Button type="button" look="add" sign="file" onClick={() => input.current?.click()}>
        {t("prog.import.import")}
      </Button>
      {problem && (
        <div className="basis-full">
          <Problem>{problem}</Problem>
        </div>
      )}
      {said && (
        <p role="status" className={`basis-full ${said.look}`}>
          {said.text}
        </p>
      )}
      {file && (
        <div className="basis-full space-y-3 bg-plate p-3">
          <div className="flex flex-wrap items-end gap-3">
            {file.parts.length > 1 && (
              <label className={fieldLabel}>
                <span className="block">{t("prog.import.part")}</span>
                <select className={field} value={part} onChange={(event) => setPart(event.target.value)}>
                  <option value="">{t("prog.import.allParts")}</option>
                  {file.parts.map((each) => (
                    <option key={each} value={each}>
                      {each}
                    </option>
                  ))}
                </select>
              </label>
            )}
          </div>
          {found && appended && (
            <p role="status" className="text-small text-text-muted">
              {[...counted(appended, "prog.import.rows"), ...leftOut(found)].join(" · ")}
            </p>
          )}
          <div className="flex flex-wrap gap-2">
            <Button type="button" look="primary" sign="add" disabled={appended === null || appended.added === 0} onClick={add}>
              {t("prog.import.add")}
            </Button>
            <Button type="button" look="secondary" sign="close" onClick={() => setFile(null)}>
              {t("stations.cancel")}
            </Button>
          </div>
        </div>
      )}
    </>
  );
}
