import { useI18n } from "../i18n";
import { pieceText } from "../pieceLabel";
import { cell, field } from "../ui";
import { LinkButton, SignatureButton } from "./BlockButtons";
import { readRow, withLeaves, writeRow } from "./browse";
import { SourceCell, TargetCell } from "./Cells";
import { textField } from "./edit";
import { FileImport } from "./FileImport";
import { Labelled, Timeout } from "./Labelled";
import { type Above, executeByName, writeByName } from "./link";
import type { ProcedureInput, ProcedureOutput, ReadTag, Step, WriteTag } from "./model";
import { sourcePaste, tagPaste, targetPaste, textPaste } from "./paste";
import { usePieces } from "./pieces";
import type { ReadSignature } from "./signature";
import { Rows, tagCells } from "./Table";

type Props = {
  step: Step;
  // Null where the block cannot be changed, so there is nothing to fill.
  readSignature: ReadSignature | null;
  // What the blocks above can hand on; null where the block cannot be
  // changed, so there is nothing to link.
  above: Above | null;
  // How many more tags the transaction takes.
  room: number;
  onChange: (step: Step) => void;
};

// One step opened: its fields, and its tags or parameters as a table, a row
// each. A step of no known kind has no form; the JSON shows it.
export function StepForm({ step, readSignature, above, room, onChange }: Props) {
  const { t } = useI18n();
  // A parameter's type in the words of the station's database provider.
  const { page, parameterType } = usePieces();
  const typeLabel = parameterType === null ? t("prog.form.parameterType") : pieceText(t, parameterType);
  if ("set" in step && step.set) {
    const set = step.set;
    return (
      <div className="flex flex-wrap gap-3">
        <Labelled label={t("prog.form.variable")}>
          <input className={field} value={set.variable ?? ""} onChange={(event) => onChange({ set: { ...set, variable: textField(event.target.value) } })} />
        </Labelled>
        <Labelled label={t("prog.form.source")}>
          <SourceCell row={set} kinds={["from", "value"]} onChange={(next) => onChange({ set: next })} />
        </Labelled>
      </div>
    );
  }
  if ("read" in step && step.read) {
    const read = step.read;
    return (
      <div className="space-y-3">
        <div className="flex flex-wrap gap-3">
          <Labelled label={t("prog.form.name")}>
            <input className={field} value={read.name ?? ""} onChange={(event) => onChange({ read: { ...read, name: textField(event.target.value) } })} />
          </Labelled>
          <Timeout value={read.timeoutMs} onChange={(timeoutMs) => onChange({ read: { ...read, timeoutMs } })} />
        </div>
        <Rows<ReadTag>
          arrays
          label={t("prog.form.tags")}
          columns={[t("prog.form.as"), t("prog.form.address"), t("prog.form.plcType"), t("prog.form.maxLength")]}
          rows={read.tags ?? []}
          empty={{}}
          paste={[textPaste("as"), ...tagPaste<ReadTag>()]}
          fromLeaves={(leaves) => withLeaves(read.tags ?? [], leaves, readRow, room)}
          onChange={(tags) => onChange({ read: { ...read, tags } })}
          actions={<FileImport writing={false} room={room} rows={read.tags ?? []} row={readRow} onChange={(tags) => onChange({ read: { ...read, tags } })} />}
          cells={(tag, change) => [
            <input
              key="as"
              aria-label={t("prog.form.as")}
              className={cell}
              value={tag.as ?? ""}
              onChange={(event) => change({ ...tag, as: textField(event.target.value) })}
            />,
            ...tagCells(tag, change, t, true),
          ]}
        />
      </div>
    );
  }
  if ("write" in step && step.write) {
    const write = step.write;
    return (
      <div className="space-y-3">
        <div className="flex flex-wrap gap-3">
          <Labelled label={t("prog.form.name")}>
            <input className={field} value={write.name ?? ""} onChange={(event) => onChange({ write: { ...write, name: textField(event.target.value) } })} />
          </Labelled>
          <Labelled label={t("prog.form.fromPacket")}>
            <input
              className={field}
              value={write.fromPacket ?? ""}
              onChange={(event) => onChange({ write: { ...write, fromPacket: textField(event.target.value) } })}
            />
          </Labelled>
          {above && page && <LinkButton link={() => writeByName(write, above, page.lastMember)} onChange={(next) => onChange({ write: next })} />}
          <Timeout value={write.timeoutMs} onChange={(timeoutMs) => onChange({ write: { ...write, timeoutMs } })} />
        </div>
        <Rows<WriteTag>
          arrays
          label={t("prog.form.tags")}
          columns={[t("prog.form.address"), t("prog.form.plcType"), t("prog.form.maxLength"), t("prog.form.source")]}
          rows={write.tags ?? []}
          empty={{ from: "" }}
          paste={[...tagPaste<WriteTag>(), sourcePaste]}
          fromLeaves={(leaves) => withLeaves(write.tags ?? [], leaves, writeRow, room)}
          onChange={(tags) => onChange({ write: { ...write, tags } })}
          actions={<FileImport writing room={room} rows={write.tags ?? []} row={writeRow} onChange={(tags) => onChange({ write: { ...write, tags } })} />}
          cells={(tag, change) => [...tagCells(tag, change, t, true), <SourceCell key="source" row={tag} kinds={["from", "value"]} onChange={change} />]}
        />
      </div>
    );
  }
  if ("execute" in step && step.execute) {
    const execute = step.execute;
    const parameterCells = <T extends { parameter?: string; type?: string }>(row: T, change: (row: T) => void) => [
      <input
        key="parameter"
        aria-label={t("prog.form.parameter")}
        className={cell}
        value={row.parameter ?? ""}
        onChange={(event) => change({ ...row, parameter: textField(event.target.value) })}
      />,
      <input
        key="type"
        aria-label={typeLabel}
        className={cell}
        value={row.type ?? ""}
        onChange={(event) => change({ ...row, type: textField(event.target.value) })}
      />,
    ];
    return (
      <div className="space-y-3">
        <div className="flex flex-wrap gap-3">
          <Labelled label={t("prog.form.procedure")}>
            <input
              className={field}
              value={execute.procedureName ?? ""}
              onChange={(event) => onChange({ execute: { ...execute, procedureName: textField(event.target.value) } })}
            />
          </Labelled>
          {readSignature && <SignatureButton execute={execute} read={readSignature} onChange={(next) => onChange({ execute: next })} />}
          {above && <LinkButton link={() => executeByName(execute, above)} onChange={(next) => onChange({ execute: next })} />}
          <Timeout value={execute.timeoutMs} onChange={(timeoutMs) => onChange({ execute: { ...execute, timeoutMs } })} />
        </div>
        <Rows<ProcedureInput>
          label={t("prog.form.inputs")}
          columns={[t("prog.form.parameter"), typeLabel, t("prog.form.source")]}
          rows={execute.inputs ?? []}
          empty={{ from: "" }}
          paste={[textPaste("parameter"), textPaste("type"), sourcePaste]}
          onChange={(inputs) => onChange({ execute: { ...execute, inputs } })}
          cells={(input, change) => [
            ...parameterCells(input, change),
            <SourceCell key="source" row={input} kinds={["from", "value", "fromPacket"]} onChange={change} />,
          ]}
        />
        <Rows<ProcedureOutput>
          label={t("prog.form.outputs")}
          columns={[t("prog.form.parameter"), typeLabel, t("prog.form.target")]}
          rows={execute.outputs ?? []}
          empty={{ to: "" }}
          paste={[textPaste("parameter"), textPaste("type"), targetPaste]}
          onChange={(outputs) => onChange({ execute: { ...execute, outputs } })}
          cells={(output, change) => [...parameterCells(output, change), <TargetCell key="target" row={output} onChange={change} />]}
        />
      </div>
    );
  }
  return null;
}
