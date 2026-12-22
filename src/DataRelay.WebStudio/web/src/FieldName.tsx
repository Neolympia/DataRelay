// The field a finding or a difference is about, in the reader's words; the
// path as the file writes it shows on hover, for whoever edits the JSON by
// hand or follows the integrators' guide. Nothing when it is about the
// place the reader is already in.
export function FieldName({ text, path }: { text: string; path: string }) {
  return text === "" ? null : (
    <span className="font-medium" title={path}>
      {text}:{" "}
    </span>
  );
}
