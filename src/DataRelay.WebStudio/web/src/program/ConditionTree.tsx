import type { ReactNode } from "react";
import { useI18n } from "../i18n";
import { useConfirm } from "../useConfirm";
import { Button } from "../Button";
import { cell, cellButton } from "../ui";
import { type ConditionKind, conditionKind, conditionKindTexts, lostBy, newCondition, startTexts, withKind } from "./condition";
import { textField, withoutRow, withRow } from "./edit";
import type { Comparison, Condition, EventKind, Tag } from "./model";
import { tagCells } from "./Table";

type Props = {
  condition: Condition | undefined;
  // Undefined when the start condition is removed whole: it then leaves
  // the file, and the server reports it missing rather than broken.
  onChange: (condition: Condition | undefined) => void;
};

// Every kind is offered at every place, an event under NOT included: where
// a block may stand is the engine's rule, and the server names a block that
// breaks it, so the rule is written once.
const kinds: ConditionKind[] = ["all", "any", "not", "compare", "event"];
const comparisons: Comparison[] = ["Equal", "NotEqual", "Greater", "Less", "GreaterOrEqual", "LessOrEqual"];
const events: EventKind[] = ["RisingEdge", "FallingEdge", "Changed"];

// The start condition as a tree of blocks, each one behind its rail, which
// costs a phone's narrow column little at each level: AND and OR hold
// their parts below them, NOT the one it negates, a comparison or an event
// its tag. With no condition yet, the kind of the first block is chosen.
export function ConditionTree({ condition, onChange }: Props) {
  return <Block condition={condition} onChange={onChange} onRemove={condition === undefined ? undefined : () => onChange(undefined)} />;
}

function Block({
  condition,
  onChange,
  onRemove,
}: {
  condition: Condition | undefined;
  onChange: (condition: Condition) => void;
  // Undefined where a block cannot be taken away: what NOT negates is
  // changed, never removed, since NOT cannot stand empty.
  onRemove: (() => void) | undefined;
}) {
  const { t } = useI18n();
  const kind = conditionKind(condition);
  const [ask, asking] = useConfirm();
  // A change of kind that would lose blocks inside asks first: nothing
  // but leaving the program unsaved brings them back.
  const choose = (next: ConditionKind) => {
    const lost = lostBy(condition, next);
    const change = () => onChange(withKind(condition, next));
    if (lost === 0) {
      change();
      return;
    }
    ask(
      { title: t("prog.cond.kindTitle"), consequence: t("prog.cond.kindConsequence", { count: lost }), confirm: t("prog.cond.kindChange"), sign: "compare" },
      change,
    );
  };
  return (
    <div className="space-y-2 border-l-2 border-line-strong pl-2">
      {asking}
      <div className="flex flex-wrap items-end gap-2">
        <Field label={t("prog.cond.kind")} width="w-36">
          <select aria-label={t("prog.cond.kind")} className={cell} value={kind ?? ""} onChange={(event) => choose(event.target.value as ConditionKind)}>
            {kind === null && <option value="" />}
            {kinds.map((each) => (
              <option key={each} value={each}>
                {t(conditionKindTexts[each])}
              </option>
            ))}
          </select>
        </Field>
        {condition !== undefined && <Leaf condition={condition} onChange={onChange} />}
        {onRemove && (
          <button type="button" className={`${cellButton} ml-auto`} aria-label={t("prog.cond.remove")} title={t("prog.cond.remove")} onClick={onRemove}>
            ×
          </button>
        )}
      </div>
      {condition !== undefined && <Parts condition={condition} onChange={onChange} />}
    </div>
  );
}

// A comparison's or an event's own fields, beside its kind.
function Leaf({ condition, onChange }: { condition: Condition; onChange: (condition: Condition) => void }) {
  const { t } = useI18n();
  if ("compare" in condition && condition.compare) {
    const compare = condition.compare;
    return (
      <>
        <TagFields tag={compare.tag} onChange={(tag) => onChange({ compare: { ...compare, tag } })} />
        <Field label={t("prog.cond.compareIs")} width="w-24">
          <Choice
            label={t("prog.cond.compareIs")}
            value={compare.is}
            options={comparisons.map((each) => [each, t(startTexts[each], { value: "" }).trim()])}
            onChange={(is) => onChange({ compare: { ...compare, is: is as Comparison | undefined } })}
          />
        </Field>
        <Field label={t("prog.form.value")} width="w-32">
          <input
            aria-label={t("prog.form.value")}
            className={cell}
            value={compare.value ?? ""}
            onChange={(event) => onChange({ compare: { ...compare, value: textField(event.target.value) } })}
          />
        </Field>
      </>
    );
  }
  if ("event" in condition && condition.event) {
    const event = condition.event;
    return (
      <>
        <TagFields tag={event.tag} onChange={(tag) => onChange({ event: { ...event, tag } })} />
        <Field label={t("prog.cond.eventIs")} width="w-44">
          <Choice
            label={t("prog.cond.eventIs")}
            value={event.is}
            options={events.map((each) => [each, t(startTexts[each])])}
            onChange={(is) => onChange({ event: { ...event, is: is as EventKind | undefined } })}
          />
        </Field>
      </>
    );
  }
  return null;
}

// The blocks inside a combination, each removable, with one more to add;
// the block NOT negates, which can only be changed.
function Parts({ condition, onChange }: { condition: Condition; onChange: (condition: Condition) => void }) {
  const { t } = useI18n();
  if ("not" in condition) {
    return (
      <Inside>
        <Block condition={condition.not ?? undefined} onChange={(not) => onChange({ not })} onRemove={undefined} />
      </Inside>
    );
  }
  if (!("all" in condition) && !("any" in condition)) {
    return null;
  }
  const parts = ("all" in condition ? condition.all : condition.any) ?? [];
  const rebuilt = (next: Condition[]): Condition => ("all" in condition ? { all: next } : { any: next });
  return (
    <Inside>
      {parts.map((part, index) => (
        // Blocks have no identity of their own in the file: they are known by their place.
        <Block
          key={index}
          condition={part}
          onChange={(next) => onChange(rebuilt(withRow(parts, index, next)))}
          onRemove={() => onChange(rebuilt(withoutRow(parts, index)))}
        />
      ))}
      <Button type="button" look="secondary" sign="add" onClick={() => onChange(rebuilt([...parts, newCondition("compare")]))}>
        {t("prog.cond.add")}
      </Button>
    </Inside>
  );
}

// A leaf's tag: its node, its PLC type and its length, each with its name
// above it, as a table's columns would have.
function TagFields({ tag, onChange }: { tag: Tag | undefined; onChange: (tag: Tag) => void }) {
  const { t } = useI18n();
  const labels: [string, string][] = [
    [t("prog.form.address"), "flex-1"],
    [t("prog.form.plcType"), "w-32"],
    [t("prog.form.maxLength"), "w-24"],
  ];
  return tagCells<Tag>(tag ?? {}, onChange, t).map((content, index) => (
    <Field key={labels[index][0]} label={labels[index][0]} width={labels[index][1]}>
      {content}
    </Field>
  ));
}

// A field of a block with its name shown above it.
function Field({ label, width, children }: { label: string; width: string; children: ReactNode }) {
  return (
    <div className={width}>
      <span aria-hidden="true" className="block pb-0.5 text-label text-text-dim">
        {label}
      </span>
      {children}
    </div>
  );
}

function Inside({ children }: { children: ReactNode }) {
  return <div className="space-y-2 pl-2">{children}</div>;
}

// A choice that shows a value written by hand outside the list as it is,
// for the server to name, and an empty one when none is written.
function Choice({
  label,
  value,
  options,
  onChange,
}: {
  label: string;
  value: string | undefined;
  options: [string, string][];
  onChange: (value: string | undefined) => void;
}) {
  const known = options.some(([each]) => each === value);
  return (
    <select aria-label={label} className={cell} value={value ?? ""} onChange={(event) => onChange(textField(event.target.value))}>
      {(value === undefined || !known) && <option value={value ?? ""}>{value ?? ""}</option>}
      {options.map(([each, text]) => (
        <option key={each} value={each}>
          {text}
        </option>
      ))}
    </select>
  );
}
