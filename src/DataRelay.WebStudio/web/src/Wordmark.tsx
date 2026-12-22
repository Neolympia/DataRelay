import { useI18n } from "./i18n";

// The product's name, the same in every language. A screen reader hears the
// studio's title instead of the letters and the slash. A browser's translator
// leaves it alone: "DATA" and "RELAY" are a name, not English words.
export function Wordmark({ as: Tag }: { as: "h1" | "p" }) {
  const { t } = useI18n();

  return (
    <Tag className="flex min-h-14 items-center whitespace-nowrap font-display text-section-title font-extrabold">
      <span aria-hidden="true" translate="no">
        DATA<span className="text-acid">/</span>RELAY
      </span>
      <span className="sr-only">{t("app.title")}</span>
    </Tag>
  );
}

// The name again, large, beside the sign-in: a welcome that says where one is. Only
// drawn: the bar's wordmark is the one a screen reader hears.
export function WordmarkLarge() {
  return (
    <p aria-hidden="true" translate="no" className="font-display text-mark font-extrabold uppercase">
      DATA<span className="text-acid">/</span>
      <br />
      RELAY
    </p>
  );
}
