import { useState, type FormEvent } from "react";
import type { Outcome, Refused } from "../access";
import { ConfirmDialog } from "../ConfirmDialog";
import { clock } from "../format";
import { FormSection } from "../FormSection";
import { useI18n } from "../i18n";
import { Modal } from "../Modal";
import { Problem } from "../Problem";
import { ScrollBox } from "../ScrollBox";
import { Button } from "../Button";
import { caption, field, fieldLabel, hint, windowForm, windowFrame, windowMiddle, windowTitle } from "../ui";
import { useRefusal } from "../useRefusal";
import { WindowAnswers } from "../WindowAnswers";
import { ConnectionFields } from "./ConnectionFields";
import { formOf, typedIn, type ConnectionForm } from "./connectionForm";
import {
  checkDatabase,
  lookOf,
  lookOfAnswer,
  removeDatabase,
  setDatabase,
  tryConnection,
  type Answer,
  type Database,
  type DatabaseList,
  type Provider,
  type Standing,
} from "./databases";
import { DatabaseStatusInFull } from "./DatabaseStatus";

type Props = {
  // Null for a new one.
  database: Database | null;
  standing: Standing | undefined;
  providers: Provider[];
  writable: boolean;
  onAnswered: (standing: Standing) => void;
  onChanged: (next: DatabaseList, name: string) => void;
  onClose: () => void;
};

// A database, added or opened: how it stands and why, its connection, which can be tried
// before it is saved, and its removal. Saved, the window closes and the column shows what
// the database answers.
export function DatabaseDialog({ database, standing, providers, writable, onAnswered, onChanged, onClose }: Props) {
  const { t, tn, language } = useI18n();
  const explain = useRefusal();
  const [name, setName] = useState("");
  const [form, setForm] = useState<ConnectionForm>(() => formOf(database, providers));
  const [tried, setTried] = useState<Answer | null>(null);
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<Refused | null>(null);
  const [asking, setAsking] = useState(false);
  const typed = typedIn(form);

  // One request at a time; what it gives, or null once its refusal is shown.
  async function run<T>(request: Promise<Outcome<T>>): Promise<T | null> {
    setBusy(true);
    const outcome = await request;
    setBusy(false);
    setError(outcome.ok ? null : outcome);
    return outcome.ok ? outcome.data : null;
  }

  async function check(kept: Database) {
    const answer = await run(checkDatabase(kept.name));
    if (answer !== null) {
      onAnswered(answer);
    }
  }

  async function tryIt() {
    setTried(null);
    setTried(typed && (await run(tryConnection(typed))));
  }

  async function save(event: FormEvent) {
    event.preventDefault();
    const chosen = database?.name ?? name.trim();
    const next = typed && (await run(setDatabase(chosen, typed)));
    if (next !== null) {
      onChanged(next, chosen);
      onClose();
    }
  }

  async function remove(event: FormEvent, kept: Database) {
    event.preventDefault();
    const next = await run(removeDatabase(kept.name));
    if (next === null) {
      setAsking(false);
    } else {
      onChanged(next, kept.name);
      onClose();
    }
  }

  return (
    <>
      <Modal
        onClose={onClose}
        labelledBy="database-title"
        onSubmit={(event) => void save(event)}
        className={`flex max-h-[85vh] ${windowForm} flex-col gap-6 ${windowFrame}`}
      >
        {database === null ? (
          <h2 id="database-title" className={windowTitle}>
            {t("databases.add")}
          </h2>
        ) : (
          // The window opens on its name, not on a field, which a stray key would change.
          <h2
            id="database-title"
            tabIndex={-1}
            data-autofocus
            translate="no"
            className="font-mono text-window-title font-bold text-text outline-hidden [overflow-wrap:anywhere]"
          >
            {database.name}
          </h2>
        )}

        <ScrollBox className={windowMiddle}>
          <div className="space-y-10">
            {database !== null && (
              <div className="space-y-4">
                <div role="status">
                  <DatabaseStatusInFull look={lookOf(database, standing)} detail={standing?.detail ?? null} />
                </div>
                <p className={hint}>
                  {database.stations.length === 0
                    ? t("databases.usedByNone")
                    : tn("databases.usedBy", { stations: <span translate="no">{database.stations.join(", ")}</span> })}
                </p>
                {database.state === "Sealed" && (
                  <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
                    <Button type="button" look="secondary" sign="test" disabled={busy} onClick={() => void check(database)}>
                      {t("databases.check")}
                    </Button>
                    {standing && <span className={caption}>{t("databases.checkedAt", { time: clock(standing.checkedAt, language) })}</span>}
                  </div>
                )}
              </div>
            )}

            <FormSection title={t("databases.connectionSection")} ruled={database !== null}>
              {database === null && (
                <div className={fieldLabel}>
                  <label htmlFor="database-name">{t("databases.name")}</label>
                  <input
                    id="database-name"
                    className={`${field} font-mono`}
                    value={name}
                    onChange={(event) => setName(event.target.value)}
                    autoComplete="off"
                    spellCheck={false}
                    aria-describedby="database-name-hint"
                    data-autofocus
                  />
                  <span id="database-name-hint" className={`block ${caption}`}>
                    {t("databases.nameHint")}
                  </span>
                </div>
              )}
              <ConnectionFields
                form={form}
                providers={providers}
                holdsMore={database?.connection?.holdsMore ?? false}
                passwordKept={database?.state === "Sealed"}
                onChange={(next) => {
                  setForm(next);
                  setTried(null);
                }}
              />
              <div className="space-y-3">
                <Button type="button" look="secondary" sign="test" disabled={busy || typed === null} onClick={() => void tryIt()}>
                  {t("databases.test")}
                </Button>
                <div role="status">{tried && <DatabaseStatusInFull look={lookOfAnswer(tried)} detail={tried.detail} />}</div>
              </div>
            </FormSection>

            {database !== null && database.state !== "Absent" && (
              <FormSection title={t("databases.removeSection")} intro={t("databases.removeConsequence")}>
                <Button type="button" look="secondary" sign="remove" disabled={busy || !writable} onClick={() => setAsking(true)}>
                  {t("databases.remove")}
                </Button>
              </FormSection>
            )}
          </div>
        </ScrollBox>

        <div className="space-y-4">
          {error && <Problem>{explain(error)}</Problem>}
          {database !== null && database.stations.length > 0 && <p className={caption}>{t("databases.restartHint")}</p>}
          <WindowAnswers
            confirm={t("databases.save")}
            sign="save"
            disabled={busy || !writable || typed === null || (database === null && name.trim() === "")}
            onCancel={onClose}
          />
        </div>
      </Modal>

      {asking && database !== null && (
        <ConfirmDialog
          id="remove-database-title"
          title={t("databases.removeTitle", { name: database.name })}
          consequence={t("databases.removeConsequence")}
          confirm={t("databases.remove")}
          sign="remove"
          busy={busy}
          onClose={() => setAsking(false)}
          onConfirm={(event) => void remove(event, database)}
        />
      )}
    </>
  );
}
