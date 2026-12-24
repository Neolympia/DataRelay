import { GivenName } from "../GivenName";
import { useI18n } from "../i18n";
import type { Key } from "../i18n/en";
import { StatusMark } from "../StatusMark";
import { Button } from "../Button";
import { hint, tab } from "../ui";

export type ProgramView = "list" | "json";
type ProgramState = "saved" | "unsaved" | "readOnly";

const viewTexts: Record<ProgramView, Key> = { list: "prog.view.list", json: "prog.view.json" };

const stateTexts: Record<ProgramState, Key> = { saved: "prog.state.saved", unsaved: "prog.state.unsaved", readOnly: "prog.state.readOnly" };

type Props = {
  name: string;
  named: boolean;
  state: ProgramState;
  view: ProgramView;
  onView: (view: ProgramView) => void;
  // Null where the transaction cannot be changed from here.
  onSave: (() => void) | null;
  canSave: boolean;
};

const looks = {
  saved: { shape: "filled", mark: "text-text-dim", word: "text-text-muted" },
  unsaved: { shape: "half", mark: "text-cyan", word: "text-cyan" },
  readOnly: { shape: "hollow", mark: "text-text-dim", word: "text-text-muted" },
} as const;

// Which transaction this is, whether the page holds what the file holds, and
// the view, offered only where the program can be saved. Save is its one
// action: deleting the transaction waits at the foot of the page. Its height
// does not follow the state, nor do the messages under it move it, so nothing
// shifts under the hand when the first change is typed.
export function ProgramHeader({ name, named, state, view, onView, onSave, canSave }: Props) {
  const { t } = useI18n();
  const look = looks[state];

  return (
    <div className="space-y-3 border-b border-line">
      <div className="flex flex-wrap items-start justify-between gap-x-6 gap-y-3">
        <h2 className={`min-w-0 font-display text-tile-title font-bold uppercase [overflow-wrap:anywhere] ${named ? "" : "opacity-70"}`}>
          <GivenName name={name} named={named} />
        </h2>
        {onSave && (
          <Button type="button" look="primary" sign="save" className="min-h-11" disabled={!canSave} onClick={onSave}>
            {t("prog.save")}
          </Button>
        )}
      </div>
      <p className="flex flex-wrap items-center gap-x-4 gap-y-1">
        <span role="status" className={`inline-flex shrink-0 items-center gap-2 font-mono text-label uppercase ${look.word}`}>
          <StatusMark shape={look.shape} className={look.mark} />
          <span>{t(stateTexts[state])}</span>
        </span>
        <span className={hint}>{state === "readOnly" ? t("prog.readOnly") : t("prog.saveMeans")}</span>
      </p>
      {onSave && (
        <div className="flex" role="group" aria-label={t("prog.view")}>
          {(["list", "json"] as const).map((each) => (
            <button key={each} type="button" aria-pressed={view === each} className={tab(view === each)} onClick={() => onView(each)}>
              {t(viewTexts[each])}
            </button>
          ))}
        </div>
      )}
    </div>
  );
}
