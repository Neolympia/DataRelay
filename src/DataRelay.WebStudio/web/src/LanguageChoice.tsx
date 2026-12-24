import { languages, useI18n, type Language } from "./i18n";
import { LanguageName } from "./LanguageName";
import { forcedSelection, languageChip, notice } from "./ui";
import { useLanguageChoice } from "./useLanguageChoice";

// The page's language where a page has room for it: every language in sight, on the chips
// the top bar's menu holds, and one click to change it. Buttons rather than radios, whose
// arrows would load and keep each language passed on the way to another.
export function LanguageChoice({ onChange }: { onChange: (language: Language) => void }) {
  const { t } = useI18n();
  const { language, choose, notLoaded } = useLanguageChoice(onChange);

  return (
    <div className="space-y-3">
      {/* Each language is named in itself: a browser's translator must leave every name as it is. */}
      <div role="group" aria-label={t("language.label")} translate="no" className="grid grid-cols-3 gap-1.5">
        {languages.map((each) => {
          const shown = each.code === language;
          return (
            <button
              key={each.code}
              type="button"
              lang={each.code}
              aria-pressed={shown}
              onClick={() => choose(each.code)}
              // The cut corners clip what is drawn outside them, so the focus is a line far enough inside to miss them.
              className={`${languageChip} text-left transition-colors focus-visible:-outline-offset-8 ${
                shown ? `bg-acid text-on-bright focus-visible:outline-on-bright ${forcedSelection}` : "bg-plate-raised text-text hover:bg-line"
              }`}
            >
              <LanguageName {...each} />
            </button>
          );
        })}
      </div>
      {notLoaded && (
        <p role="alert" className={notice}>
          {t("language.notLoaded")}
        </p>
      )}
    </div>
  );
}
