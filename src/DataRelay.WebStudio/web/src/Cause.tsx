import { useLayoutEffect, useRef, useState } from "react";
import { useI18n } from "./i18n";

// Why a station or a run needs somebody, as the PLC, the database or the operating
// system said it: often long, in another language, with addresses that do not break. A
// few lines say enough to act; the whole text is one press away, since a technician
// searches for it word for word. On a station's lit head it takes the field's
// near-black; in a transaction's row it is smaller, and its button stands above the
// row's own, stretched over it.
const looks = {
  head: { text: "max-w-[80ch] text-body font-medium", cut: "line-clamp-4", button: "text-small" },
  row: { text: "text-label text-hot", cut: "line-clamp-2", button: "relative z-10 text-label" },
};

export function Cause({ text, on }: { text: string; on: keyof typeof looks }) {
  const { t } = useI18n();
  const look = looks[on];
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
      <p ref={shown} className={`${look.text} [overflow-wrap:anywhere] ${whole ? "" : look.cut}`}>
        {text}
      </p>
      {(cut || whole) && (
        <button
          type="button"
          aria-expanded={whole}
          className={`${look.button} min-h-8 font-semibold underline underline-offset-2 finger:min-h-11`}
          onClick={() => setWhole(!whole)}
        >
          {whole ? t("cause.less") : t("cause.more")}
        </button>
      )}
    </div>
  );
}
