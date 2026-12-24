import { useId } from "react";
import { Glyph } from "./Glyph";
import { secondary } from "./ui";

type Props = {
  // What the button says, and the field's name when it has no name above it.
  label: string;
  // The field's name above the button, as every field is named, where one is wanted.
  field?: string;
  accept: string;
  // The name of the file chosen, said beside the button and to a screen reader with it.
  chosen: string;
  onChoose: (file: File | null) => void;
};

// The browser's own file control speaks the browser's language, not the page's: the
// field hides behind a button of ours, still reached by Tab, its ring on the button. The
// field is emptied once read, so the same file can be chosen again, which a browser
// otherwise reports as no change.
export function FilePicker({ label, field, accept, chosen, onChoose }: Props) {
  const fieldId = useId();
  const buttonId = useId();
  const chosenId = useId();

  return (
    <div className="space-y-1">
      {field !== undefined && (
        <p id={fieldId} className="text-small text-text-muted">
          {field}
        </p>
      )}
      <div className="flex flex-wrap items-center gap-x-3 gap-y-1">
        <label
          className={`${secondary} cursor-pointer hover:border-text has-focus-visible:outline-2 has-focus-visible:outline-offset-2 has-focus-visible:outline-acid`}
        >
          <input
            className="sr-only"
            type="file"
            accept={accept}
            aria-labelledby={field === undefined ? undefined : `${fieldId} ${buttonId}`}
            aria-describedby={chosenId}
            onChange={(e) => {
              onChoose(e.target.files?.[0] ?? null);
              e.target.value = "";
            }}
          />
          <Glyph name="file" className="h-4 w-4" />
          <span id={buttonId}>{label}</span>
        </label>
        <span id={chosenId} aria-live="polite" className="break-all font-mono text-label text-text-muted">
          {chosen}
        </span>
      </div>
    </div>
  );
}
