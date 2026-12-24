import type { languages } from "./i18n";

// What a language's chip holds, in the top bar's menu and on My account alike: its code in
// capitals over its name in its own script, so a reader finds theirs at a glance. The code
// is only for the eye: a screen reader hears the name.
export function LanguageName({ code, name }: (typeof languages)[number]) {
  return (
    <>
      <span aria-hidden="true" className="font-display text-section-title font-extrabold uppercase tracking-wide">
        {code}
      </span>
      <span className="text-row font-semibold">{name}</span>
    </>
  );
}
