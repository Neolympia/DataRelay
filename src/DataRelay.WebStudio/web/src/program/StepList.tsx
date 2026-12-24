import { type ReactNode, useState } from "react";
import { useFieldPath } from "../fieldPath";
import { useI18n } from "../i18n";
import type { Problem } from "../transactions";
import { roomFor } from "./browse";
import { ConditionTree } from "./ConditionTree";
import { startKey } from "./condition";
import { openMoved, openWithout, type StepKind, withEnd, withMovedStep, withNewStep, withoutStep, withStep } from "./edit";
import { EndForm } from "./EndForm";
import { Glyph, type GlyphName } from "../Glyph";
import { dataAbove } from "./link";
import type { Program } from "./model";
import { answers, answerTexts, blockTexts, conditionText, linePath, type Place, stepSummary } from "./outline";
import { OverclockField } from "./OverclockField";
import { panelTarget } from "./panelTarget";
import { PlcSide } from "./PlcPanel";
import type { ReadSignature } from "./signature";
import { StepForm } from "./StepForm";
import { type Form, Line, rail, RailGlyph, railed } from "./StepLine";
import { useConfirm } from "../useConfirm";
import { Count, Missing, Parts, StepText } from "./StepText";
import { VariableTable } from "./VariableTable";

type Props = {
  program: Program;
  problems: Map<Place, Problem[]>;
  warnings: Map<Place, Problem[]>;
  // The transaction's own place in the station file, where the paths of
  // its findings start.
  within: string;
  readSignature: ReadSignature | null;
  // Null when the program can be read but not changed: the forms open
  // with their fields off.
  onChange: ((program: Program) => void) | null;
};

// The program as a list, top to bottom as it runs, each line with what
// validation found about it. A step's line opens into its form; several can
// be open at once, to compare them; so can the start, the variables and the
// answer. Whoever may change the program also adds steps just above the
// answer, where they land, moves them one place at a time and removes them,
// and fills them from the PLC panel beside it.
export function StepList({ program, problems, warnings, within, readSignature, onChange }: Props) {
  const { t } = useI18n();
  const field = useFieldPath({ path: within, node: program });
  const [open, setOpen] = useState<ReadonlySet<number>>(new Set());
  const [ask, asking] = useConfirm();
  // The lines that are not steps, open by their place.
  const [fixedOpen, setFixedOpen] = useState<ReadonlySet<Place>>(new Set());
  const words = {
    and: t("prog.list.and"),
    or: t("prog.list.or"),
    not: t("prog.list.not"),
    leaf: (is: string | null, value: string | null) => {
      const key = startKey(is);
      return key === null ? "?" : t(key, { value: value ?? "" });
    },
  };
  const start = conditionText(program.start, words);
  const variables = program.variables ?? [];
  const steps = program.steps ?? [];
  const end = program.end;
  const answer = end ? answers.filter((part) => end[part]?.address?.trim()) : [];
  const room = roomFor(program);
  const line = (place: Place, glyph: GlyphName, block: string, body: ReactNode, form?: Form, tools?: ReactNode) => (
    <Line
      key={place}
      at={place === "start" ? "first" : place === "end" ? "last" : "through"}
      glyph={glyph}
      block={block}
      problems={problems.get(place) ?? []}
      warnings={warnings.get(place) ?? []}
      field={(path) => field(path, linePath(place, within))}
      form={form}
      tools={tools}
    >
      {body}
    </Line>
  );
  const fixedForm = (place: Place, content: ReactNode): Form => ({
    open: fixedOpen.has(place),
    toggle: () => setFixedOpen((now) => toggled(now, place)),
    content: <Fields off={onChange === null}>{content}</Fields>,
  });
  const toggle = (index: number) => setOpen((now) => toggled(now, index));
  const add = (kind: StepKind) => {
    onChange?.(withNewStep(program, kind));
    setOpen((now) => new Set(now).add(steps.length));
  };
  const move = (index: number, by: -1 | 1) => {
    onChange?.(withMovedStep(program, index, by));
    setOpen((now) => openMoved(now, index, by));
  };
  // A step leaves only once confirmed: nothing undoes it but leaving the
  // program unsaved, and a READ ALL may hold hundreds of tags.
  const remove = (index: number, block: string) =>
    ask(
      {
        title: t("prog.step.removeTitle", { number: index + 1 }),
        consequence: t("prog.step.removeConsequence", { block }),
        confirm: t("prog.step.remove"),
        sign: "remove",
      },
      () => {
        onChange?.(withoutStep(program, index));
        setOpen((now) => openWithout(now, index));
      },
    );

  const list = (
    <div>
      {asking}
      <ol>
        {line(
          "start",
          "start",
          t("prog.block.start"),
          <>
            {start === null ? <Missing>{t("tx.noStart")}</Missing> : start}
            {program.overclock != null && <span className="ml-3 whitespace-nowrap text-acid">{t("tile.overclock", { interval: program.overclock })}</span>}
          </>,
          fixedForm(
            "start",
            <>
              <ConditionTree condition={program.start ?? undefined} onChange={(next) => onChange?.({ ...program, start: next })} />
              <OverclockField program={program} onChange={(next) => onChange?.(next)} />
            </>,
          ),
        )}
        {(variables.length > 0 || problems.has("variables") || warnings.has("variables") || onChange !== null) &&
          line(
            "variables",
            "variables",
            t("prog.block.variables"),
            variables.length === 0 ? (
              <Missing>{t("prog.list.noVariables")}</Missing>
            ) : (
              variables.map((variable) => `${variable.name?.trim() || "?"} (${variable.type?.trim() || "?"})`).join(", ")
            ),
            fixedForm("variables", <VariableTable variables={variables} onChange={(next) => onChange?.({ ...program, variables: next })} />),
          )}
        {steps.map((step, index) => {
          const summary = stepSummary(step);
          const form =
            summary.kind === "unknown"
              ? undefined
              : {
                  open: open.has(index),
                  toggle: () => toggle(index),
                  content: (
                    <Fields off={onChange === null}>
                      <StepForm
                        step={step}
                        readSignature={onChange === null ? null : readSignature}
                        above={onChange === null ? null : dataAbove(program, index)}
                        room={room}
                        onChange={(next) => onChange?.(withStep(program, index, next))}
                      />
                    </Fields>
                  ),
                };
          const block = t(blockTexts[summary.kind]);
          const tools = onChange !== null && (
            <>
              <Tool glyph="up" label={t("prog.step.up")} disabled={index === 0} onClick={() => move(index, -1)} />
              <Tool glyph="down" label={t("prog.step.down")} disabled={index === steps.length - 1} onClick={() => move(index, 1)} />
              <Tool glyph="remove" label={t("prog.step.remove")} onClick={() => remove(index, block)} />
            </>
          );
          return line(`step:${index}`, summary.kind, block, <StepText summary={summary} />, form, tools);
        })}
      </ol>
      {onChange !== null && (
        <div className={`${railed} ${rail.through}`} role="group" aria-label={t("prog.step.add")}>
          <RailGlyph name="add" className="text-text-muted" />
          <div className="flex flex-wrap items-center gap-2 border-b border-line py-2 pl-2">
            <span className="text-label text-text-muted">{t("prog.step.add")}</span>
            {(["read", "execute", "set", "write"] as const).map((kind) => (
              <button
                key={kind}
                type="button"
                className="inline-flex min-h-11 items-center gap-2 border border-dashed border-line px-3 font-display text-block-title font-bold uppercase text-text-muted transition-colors hover:border-acid hover:text-acid"
                onClick={() => add(kind)}
              >
                <Glyph name={kind} className="h-4 w-4" />
                {t(blockTexts[kind])}
              </button>
            ))}
          </div>
        </div>
      )}
      {/* The answer is a list of its own so that the row above it, which is
          not a block of the program, is not read as one of its items. */}
      <ol>
        {line(
          "end",
          "end",
          t(blockTexts.end),
          end === undefined || end === null ? (
            <Missing>{t("prog.list.noEnd")}</Missing>
          ) : answer.length > 0 || (end.reset?.length ?? 0) > 0 ? (
            <Parts
              parts={[
                ...answer.map((part) => t(answerTexts[part])),
                end.reset?.length ? <Count>{t("prog.list.resets", { count: end.reset.length })}</Count> : null,
              ]}
            />
          ) : (
            <Missing>{t("prog.list.emptyEnd")}</Missing>
          ),
          fixedForm("end", <EndForm end={end ?? {}} onChange={(next) => onChange?.(withEnd(program, next))} />),
        )}
      </ol>
    </div>
  );
  return onChange === null ? list : <PlcSide target={panelTarget(program, room, open, onChange, t)}>{list}</PlcSide>;
}

function toggled<T>(set: ReadonlySet<T>, item: T): Set<T> {
  const next = new Set(set);
  if (!next.delete(item)) {
    next.add(item);
  }
  return next;
}

// A fieldset's minimum width is its content's unless told otherwise: a wide
// table inside would widen the page instead of scrolling within it.
function Fields({ off, children }: { off: boolean; children: ReactNode }) {
  return (
    <fieldset className="min-w-0" disabled={off}>
      {children}
    </fieldset>
  );
}

function Tool({ glyph, label, disabled, onClick }: { glyph: GlyphName; label: string; disabled?: boolean; onClick: () => void }) {
  return (
    <button
      type="button"
      className="inline-flex h-11 w-9 items-center justify-center text-text-muted finger:w-11 enabled:hover:bg-plate enabled:hover:text-text disabled:opacity-40"
      aria-label={label}
      title={label}
      disabled={disabled}
      onClick={onClick}
    >
      <Glyph name={glyph} className="h-4 w-4" />
    </button>
  );
}
