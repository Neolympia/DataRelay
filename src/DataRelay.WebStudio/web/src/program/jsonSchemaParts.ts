// What the transaction editor puts in place of three of codemirror-json-schema's
// own modules (vite.config.ts swaps them), which brought most of its weight
// and nothing it uses: markdown-it with shiki to render its tooltips' texts,
// and the parsers for YAML and JSON5 with their libraries, while the editor
// reads JSON alone.

const escapes: Record<string, string> = { "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;", "'": "&#39;" };

// A tooltip's text (a field's type, a validation message that may quote the
// value typed) becomes HTML: escaped whole, with the `code` spans its own
// messages and types are written with kept as code.
export function renderMarkdown(text: string): string {
  return text.replace(/[&<>"']/g, (character) => escapes[character]).replace(/`([^`]+)`/g, "<code>$1</code>");
}

export function parseYAMLDocumentState(): never {
  throw new Error("The transaction editor reads JSON only.");
}

export function parseJSON5DocumentState(): never {
  throw new Error("The transaction editor reads JSON only.");
}
