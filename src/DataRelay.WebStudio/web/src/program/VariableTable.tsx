import { useI18n } from "../i18n";
import { numberField, textField } from "./edit";
import type { Variable } from "./model";
import { numberPaste, textPaste } from "./paste";
import { cell } from "../ui";
import { PlcTypeCell, Rows } from "./Table";

type Props = {
  variables: Variable[];
  onChange: (variables: Variable[]) => void;
};

// The transaction's local variables, a row each, typed as a tag is.
export function VariableTable({ variables, onChange }: Props) {
  const { t } = useI18n();
  return (
    <Rows<Variable>
      label={t("prog.block.variables")}
      columns={[t("prog.form.name"), t("prog.form.plcType"), t("prog.form.maxLength"), t("prog.form.initial")]}
      rows={variables}
      empty={{}}
      paste={[textPaste("name"), textPaste("type"), numberPaste("maxLength"), textPaste("initial")]}
      onChange={onChange}
      cells={(variable, change) => [
        <input
          key="name"
          aria-label={t("prog.form.name")}
          className={cell}
          value={variable.name ?? ""}
          onChange={(event) => change({ ...variable, name: textField(event.target.value) })}
        />,
        <PlcTypeCell key="type" value={variable.type} onChange={(type) => change({ ...variable, type })} />,
        <input
          key="maxLength"
          type="number"
          aria-label={t("prog.form.maxLength")}
          className={cell}
          value={variable.maxLength ?? ""}
          onChange={(event) => change({ ...variable, maxLength: numberField(event.target.value) })}
        />,
        <input
          key="initial"
          aria-label={t("prog.form.initial")}
          className={cell}
          value={variable.initial ?? ""}
          onChange={(event) => change({ ...variable, initial: textField(event.target.value) })}
        />,
      ]}
    />
  );
}
