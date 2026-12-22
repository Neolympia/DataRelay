import { useState, type DragEvent, type ReactNode } from "react";
import { useI18n } from "../i18n";
import { StatusMark } from "../StatusMark";

// A place for one file, chosen from the system's dialog by a click or a key,
// or dropped on it. Drawn as the add tile is, a dashed outline, until a file
// is in it; the outline turns acid while a file is held over it, since that is
// where it will land.
export function FileDrop({
  id,
  title,
  hint,
  accept,
  icon,
  file,
  onFile,
}: {
  id: string;
  title: string;
  hint: string;
  accept: string;
  icon: ReactNode;
  file: File | null;
  onFile: (file: File | null) => void;
}) {
  const { t } = useI18n();
  const [over, setOver] = useState(false);

  function drop(event: DragEvent) {
    event.preventDefault();
    setOver(false);
    onFile(event.dataTransfer.files[0] ?? null);
  }

  const outline = over
    ? "border-acid bg-plate text-acid"
    : file
      ? "border-line bg-plate text-text"
      : "border-dashed border-line text-text-muted hover:border-acid hover:text-acid";

  return (
    <label
      htmlFor={id}
      onDragEnter={(event) => {
        event.preventDefault();
        setOver(true);
      }}
      onDragOver={(event) => event.preventDefault()}
      onDragLeave={() => setOver(false)}
      onDrop={drop}
      className={`flex min-h-56 flex-1 cursor-pointer flex-col items-center justify-center gap-4 border p-6 text-center transition-colors focus-within:outline-2 focus-within:outline-offset-[-6px] focus-within:outline-acid ${outline}`}
    >
      <input
        id={id}
        type="file"
        accept={accept}
        aria-label={title}
        className="sr-only"
        onChange={(event) => {
          onFile(event.target.files?.[0] ?? null);
          // Emptied, so choosing the same file again after a refusal is seen.
          event.target.value = "";
        }}
      />
      <span className={file && !over ? "text-acid" : ""}>{icon}</span>
      <span className="font-display text-section-title font-bold uppercase">{title}</span>
      {file ? (
        <span className="flex max-w-full items-center gap-2 font-mono text-label">
          <StatusMark shape="filled" className="text-acid" />
          <span className="truncate">{file.name}</span>
        </span>
      ) : (
        <span className="max-w-[32ch] text-small text-text-muted">{hint}</span>
      )}
      <span className="font-mono text-label uppercase text-text-dim">{t(file ? "firstStart.chooseAnother" : "firstStart.chooseOrDrop")}</span>
    </label>
  );
}
