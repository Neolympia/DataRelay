import { useI18n } from "../i18n";
import { Path, screenFields, stepHeading, stepText } from "../StandaloneFrame";
import { field } from "../ui";

// The code from the data folder, which only somebody allowed to read that
// folder has: every action of a page served while the key is not there to use
// asks for it, since every account of this computer reaches that page.
export function CodeField({ codeFile, code, onCode, hint }: { codeFile: string; code: string; onCode: (code: string) => void; hint: string }) {
  const { t } = useI18n();

  return (
    <>
      <h2 className={stepHeading}>
        <label htmlFor="key-page-code">{t("lostKey.code")}</label>
      </h2>
      <p className={stepText}>{hint}</p>
      <Path>{codeFile}</Path>
      <input
        id="key-page-code"
        className={`${field} ${screenFields} font-mono uppercase tracking-wider`}
        value={code}
        onChange={(e) => onCode(e.target.value)}
        placeholder="XXXXX-XXXXX"
        autoComplete="off"
        required
      />
    </>
  );
}
