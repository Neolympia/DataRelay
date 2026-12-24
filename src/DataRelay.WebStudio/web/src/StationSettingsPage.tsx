import { useEffect, useMemo, useState, type ReactNode } from "react";
import type { Outcome } from "./access";
import { controllerOf, protocolFor, protocolOf, useCatalog, type Catalog, type ProtocolInfo, type SectionFieldInfo } from "./catalog";
import { readDatabases, sameName, type DatabaseList } from "./databases/databases";
import { FindingList } from "./FindingList";
import { FormSection } from "./FormSection";
import { Loading } from "./Loading";
import { useI18n } from "./i18n";
import { useUnsavedChanges } from "./route";
import { pieceText } from "./pieceLabel";
import { plcField, problemsByField, sameSettings, settingsForm, withSettings, type SettingsField, type SettingsForm } from "./settings";
import type { Problem as Finding, StationFile } from "./transactions";
import { Button } from "./Button";
import { caption, field, fieldLabel, hint, notice } from "./ui";
import { useFinding } from "./useFinding";
import { useSaveRefusal } from "./useRefusal";
import { Problem } from "./Problem";
import { protectionTexts } from "./ProtectionMeter";

type Props = {
  file: StationFile;
  problems: Finding[];
  warnings: Finding[];
  // How many saves the file shown was read after, so a save knows when its
  // file has been read back.
  readAfter: number;
  // Null when the settings can be read but not changed from here.
  onSave: ((file: StationFile) => Promise<Outcome<unknown>>) | null;
  // The last section, deleting the station's file, for whoever may.
  deletion: ReactNode;
};

// What the station needs besides its transactions: where its PLC is and how
// its protocol reaches it, which credential reaches its database, how long
// each kind of block may take and how many procedures may run at once.
// Saving writes the station's file; what runs changes when the station is
// applied. The protocol's fields are those the catalog gives for the
// station's section, or, when the file has none, for the protocol a new
// station of its controller would have; a section the catalog does not
// know, or no catalog, shows none, and says why, so a save never writes a
// second section beside the one the file holds.
export function StationSettingsPage(props: Props) {
  const { t } = useI18n();
  const known = useCatalog();
  if (known === undefined) {
    return <Loading>{t("dashboard.loading")}</Loading>;
  }
  const written = Object.keys(props.file.plc ?? {}).length > 0;
  const protocol = known === null ? null : written ? protocolOf(known, props.file.plc) : protocolFor(known, props.file.controller);
  return <SettingsEditor {...props} known={known} protocol={protocol} />;
}

function SettingsEditor({
  file,
  problems,
  warnings,
  readAfter,
  onSave,
  deletion,
  known,
  protocol,
}: Props & { known: Catalog | null; protocol: ProtocolInfo | null }) {
  const { t } = useI18n();
  const explainFinding = useFinding();
  const explain = useSaveRefusal();
  const [form, setForm] = useState<SettingsForm>(() => settingsForm(file, protocol));
  // After a save, the form it set and the reads done before it, until the
  // saved file is read back: that one holds what the server made of the
  // settings, an address completed for one, so the form is read from it
  // again, unless something was typed meanwhile.
  const [saved, setSaved] = useState<{ form: SettingsForm; readAfter: number } | null>(null);
  if (saved !== null && readAfter > saved.readAfter) {
    setSaved(null);
    if (form === saved.form) {
      setForm(settingsForm(file, protocol));
    }
  }
  const [saving, setSaving] = useState(false);
  const [saveError, setSaveError] = useState<string | null>(null);

  const { file: next, invalid } = withSettings(file, form, protocol);
  // What the form showed before anything was typed: the file, with the
  // timeouts it proposes. Proposals alone are no change to lose, but they
  // are one to save.
  const shown = useMemo(() => withSettings(file, settingsForm(file, protocol), protocol).file, [file, protocol]);
  const dirty = !sameSettings(next, shown, protocol);
  const savable = invalid.length === 0 && !sameSettings(next, file, protocol);
  const proposed = file.timeouts === undefined;
  const placed = useMemo(() => problemsByField(problems, protocol), [problems, protocol]);
  useUnsavedChanges(dirty && !saving);

  async function save() {
    setSaving(true);
    setSaveError(null);
    const outcome = await onSave!(next);
    setSaving(false);
    if (outcome.ok) {
      const sent = settingsForm(next, protocol);
      setForm(sent);
      setSaved({ form: sent, readAfter });
    } else {
      setSaveError(explain(outcome));
    }
  }

  const input = (key: Exclude<keyof SettingsForm, "plc">, extra = "") => ({
    id: `settings-${key}`,
    className: `${field} ${extra}`,
    value: form[key],
    readOnly: onSave === null,
    spellCheck: false,
    "aria-invalid": invalid.includes(key) || (!dirty && placed.has(key)),
    onChange: (event: { target: { value: string } }) => setForm({ ...form, [key]: event.target.value }),
  });

  const setPlc = (key: string, value: string) => setForm({ ...form, plc: { ...form.plc, [key]: value } });

  const findings = (key: SettingsField) => (
    <>
      {invalid.includes(key) && <span className="block text-label text-hot">{t("settings.notWhole")}</span>}
      {!dirty &&
        placed.get(key)?.map((found) => (
          <span key={found.message} className="block text-label text-hot">
            {explainFinding(found)}
          </span>
        ))}
    </>
  );

  // A number is as wide as its digits, with its unit beside it.
  const number = (key: "readMs" | "executeMs" | "writeMs" | "maxConcurrentExecutions", label: string, note?: string) => (
    <Field label={label} id={`settings-${key}`}>
      <span className="flex items-center gap-2">
        <input {...input(key, "w-32 font-mono")} inputMode="numeric" />
        {key !== "maxConcurrentExecutions" && <span className={caption}>ms</span>}
      </span>
      {note !== undefined && <span className={`block ${caption}`}>{note}</span>}
      {findings(key)}
    </Field>
  );

  // A field of the protocol's section: typed, or one of its choices. A value
  // the protocol does not offer, the one read when the file leaves it out or
  // one mistyped by hand, is shown as the file has it, with the server's
  // problem beside it.
  const sectionField = (each: SectionFieldInfo) => {
    const key = plcField(each);
    const id = `settings-${key}`;
    const value = form.plc[each.key] ?? "";
    const common = { id, className: `${field} font-mono`, value, "aria-invalid": !dirty && placed.has(key) };
    return (
      <Field key={key} label={pieceText(t, each.label)} id={id}>
        {each.choices.length === 0 ? (
          <input
            {...common}
            readOnly={onSave === null}
            spellCheck={false}
            placeholder={each === protocol?.address ? "10.0.5.12" : undefined}
            onChange={(event) => setPlc(each.key, event.target.value)}
          />
        ) : (
          <select {...common} disabled={onSave === null} onChange={(event) => setPlc(each.key, event.target.value)}>
            {(each.choices.includes(value) ? each.choices : [value, ...each.choices]).map((choice) => (
              <option key={choice} value={choice}>
                {each.protection?.[choice] ? `${choice} · ${t(protectionTexts[each.protection[choice]])}` : choice}
              </option>
            ))}
          </select>
        )}
        {each.hint !== null && <span className={`block ${caption}`}>{pieceText(t, each.hint)}</span>}
        {findings(key)}
      </Field>
    );
  };

  const pending = onSave !== null && (dirty || savable);

  return (
    <div className="space-y-12">
      {saveError !== null && <Problem>{t("prog.saveFailed", { message: saveError })}</Problem>}
      {!dirty && warnings.length > 0 && (
        <FindingList className={notice} heading={t("prog.warnings", { count: warnings.length })} items={warnings} base={{ path: "", node: file }} />
      )}

      <FormSection title={t("settings.station")} ruled={false}>
        <Field label={t("stations.name")} id="settings-name">
          <input {...input("name")} />
          {findings("name")}
        </Field>
      </FormSection>

      <FormSection title={t("settings.plc")}>
        {protocol !== null && sectionField(protocol.address)}
        <Field label={t("stations.controller")} id="settings-controller">
          <select
            id="settings-controller"
            className={field}
            value={form.controller}
            disabled={onSave === null}
            aria-invalid={!dirty && placed.has("controller")}
            onChange={(event) => setForm({ ...form, controller: event.target.value })}
          >
            {/* What the file holds outside the list stays shown as it is, with the server's problem beside it. */}
            {(known === null || controllerOf(known, form.controller) === null) && <option value={form.controller}>{form.controller}</option>}
            {known?.controllers.map((controller) => (
              <option key={controller.name} value={controller.name}>
                {pieceText(t, controller.label)}
              </option>
            ))}
          </select>
          {findings("controller")}
        </Field>
        {protocol?.fields.map((each) => sectionField(each))}
        {protocol === null && <p className={caption}>{t(known === null ? "settings.plcNoCatalog" : "settings.plcUnknown")}</p>}
      </FormSection>

      <FormSection title={t("settings.database")}>
        <Field label={t("settings.credential")} id="settings-credential">
          <DatabaseChoice
            id="settings-credential"
            value={form.credential}
            disabled={onSave === null}
            invalid={!dirty && placed.has("credential")}
            onChange={(credential) => setForm({ ...form, credential })}
          />
          <span className={`block ${caption}`}>{t("settings.credentialHint")}</span>
          {findings("credential")}
        </Field>
        {number("maxConcurrentExecutions", t("settings.concurrency"), t("settings.concurrencyHint"))}
      </FormSection>

      <FormSection title={t("settings.timeouts")} intro={proposed ? t("settings.timeoutsProposed") : t("settings.timeoutsHint")}>
        <div className="grid gap-6 sm:grid-cols-[repeat(3,max-content)]">
          {number("readMs", t("settings.readMs"))}
          {number("executeMs", t("settings.executeMs"))}
          {number("writeMs", t("settings.writeMs"))}
        </div>
      </FormSection>

      {/* One row under the form, held at the bottom of the window while something is
          left to save, so a phone never scrolls back up to save. */}
      {onSave && (
        <div
          className={`flex flex-wrap items-center justify-between gap-x-6 gap-y-3 border-t py-4 max-sm:flex-col max-sm:items-stretch ${
            pending ? "save-bar-held sticky bottom-0 z-10 border-line-strong bg-ground" : "border-line"
          }`}
        >
          {pending && <p className={hint}>{invalid.length > 0 ? t("settings.fixFields") : t("prog.unsaved")}</p>}
          <Button type="button" look="primary" sign="save" className="sm:ml-auto" disabled={!savable || saving} onClick={() => void save()}>
            {t("prog.save")}
          </Button>
        </div>
      )}

      {deletion}
    </div>
  );
}

// The databases kept, by name. What the file holds outside them stays shown as it is, with
// the server's problem beside it; whoever may not list them sees that name alone.
function DatabaseChoice({
  id,
  value,
  disabled,
  invalid,
  onChange,
}: {
  id: string;
  value: string;
  disabled: boolean;
  invalid: boolean;
  onChange: (name: string) => void;
}) {
  const { t } = useI18n();
  const [list, setList] = useState<DatabaseList | null>(null);
  useEffect(() => {
    if (!disabled) {
      void readDatabases().then(setList);
    }
  }, [disabled]);

  const kept = list?.credentials.filter((each) => each.state !== "Absent") ?? [];
  const known = kept.find((each) => sameName(each.name, value));
  return (
    <select
      id={id}
      className={`${field} font-mono`}
      value={value}
      disabled={disabled}
      aria-invalid={invalid}
      onChange={(event) => onChange(event.target.value)}
    >
      {value === "" && <option value="">{t("settings.credentialNone")}</option>}
      {value !== "" && known === undefined && <option value={value}>{list === null ? value : t("settings.credentialUnknown", { name: value })}</option>}
      {kept.map((each) => (
        // The file's own spelling of the one it names, so showing it is no change to save.
        <option key={each.name} value={each === known ? value : each.name}>
          {each === known ? value : each.name}
        </option>
      ))}
    </select>
  );
}

// The label names its control alone, so the notes below it stay out of the
// control's name.
function Field({ label, id, children }: { label: string; id: string; children: ReactNode }) {
  return (
    <div className={fieldLabel}>
      <label htmlFor={id} className="block">
        {label}
      </label>
      {children}
    </div>
  );
}
