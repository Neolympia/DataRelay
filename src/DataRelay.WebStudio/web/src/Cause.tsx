import { useLayoutEffect, useRef, useState } from "react";
import { useI18n } from "./i18n";

// Why a station needs somebody, as the PLC or the operating system said it: often long,
// in another language, with addresses that do not break. Four lines say enough to act;
// the whole text is one press away, since a technician searches for it word for word.
// It is shown on the lit head alone, so it takes the field's near-black.
export function Cause({ text }: { text: string }) {
  const { t } = useI18n();
  const shown = useRef<HTMLParagraphElement>(null);
  const [cut, setCut] = useState(false);
  const [whole, setWhole] = useState(false);

  useLayoutEffect(() => {
    const paragraph = shown.current;
    if (paragraph === null || whole) {
      return;
    }
    const measure = () => setCut(paragraph.scrollHeight > paragraph.clientHeight + 1);
    measure();
    const watch = new ResizeObserver(measure);
    watch.observe(paragraph);
    return () => watch.disconnect();
  }, [text, whole]);

  return (
    <div className="space-y-1">
      <p ref={shown} className={`max-w-[80ch] text-body font-medium [overflow-wrap:anywhere] ${whole ? "" : "line-clamp-4"}`}>
        {text}
      </p>
      {(cut || whole) && (
        <button
          type="button"
          aria-expanded={whole}
          className="min-h-8 text-small font-semibold underline underline-offset-2 finger:min-h-11"
          onClick={() => setWhole(!whole)}
        >
          {whole ? t("cause.less") : t("cause.more")}
        </button>
      )}
    </div>
  );
}
