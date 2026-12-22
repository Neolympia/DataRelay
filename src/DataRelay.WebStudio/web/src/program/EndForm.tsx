import { useI18n } from "../i18n";
import { textField } from "./edit";
import { answers, answerTexts } from "./outline";
import type { End, Reset, Tag } from "./model";
import { resetRow, withLeaves } from "./browse";
import { cell } from "../ui";
import { Rows, tagCells } from "./Table";
import { tagPaste, textPaste } from "./paste";

type Props = {
  end: End;
  onChange: (end: End) => void;
};

// The answer to the PLC: its four tags, each written or left empty, and
// the tags set back to a value once the run is over.
export function EndForm({ end, onChange }: Props) {
  const { t } = useI18n();
  const columns = [t("prog.form.address"), t("prog.form.plcType"), t("prog.form.maxLength")];
  return (
    <div className="space-y-3">
      <div className="overflow-x-auto">
        <table className="text-left text-small">
          <caption className="pb-1 text-left text-label text-text-muted">{t("prog.end.answer")}</caption>
          <thead>
            <tr>
              <th />
              {columns.map((column) => (
                <th key={column} scope="col" className="px-1 text-label font-normal text-text-dim">
                  {column}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {answers.map((part) => (
              <tr key={part}>
                <th scope="row" className="px-1 py-0.5 text-label font-normal text-text-muted">
                  {t(answerTexts[part])}
                </th>
                {tagCells<Tag>(end[part] ?? {}, (tag) => onChange({ ...end, [part]: tag }), t).map((content, column) => (
                  <td key={columns[column]} className="px-1 py-0.5 align-top">
                    {content}
                  </td>
                ))}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      <Rows<Reset>
        label={t("prog.end.resets")}
        columns={[...columns, t("prog.form.value")]}
        rows={end.reset ?? []}
        empty={{}}
        paste={[...tagPaste<Reset>(), textPaste("value")]}
        fromLeaves={(leaves) => withLeaves(end.reset ?? [], leaves, resetRow)}
        onChange={(reset) => onChange({ ...end, reset })}
        cells={(reset, change) => [
          ...tagCells(reset, change, t),
          <input
            key="value"
            aria-label={t("prog.form.value")}
            className={cell}
            value={reset.value ?? ""}
            onChange={(event) => change({ ...reset, value: textField(event.target.value) })}
          />,
        ]}
      />
    </div>
  );
}
