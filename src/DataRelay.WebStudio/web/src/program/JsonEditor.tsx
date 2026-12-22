import { json, jsonParseLinter } from "@codemirror/lang-json";
import { HighlightStyle, syntaxHighlighting } from "@codemirror/language";
import { lintGutter, linter } from "@codemirror/lint";
import { Compartment, EditorState } from "@codemirror/state";
import { EditorView, basicSetup } from "codemirror";
import { jsonSchema } from "codemirror-json-schema";
import { tags } from "@lezer/highlight";
import { useEffect, useEffectEvent, useRef } from "react";
import { useI18n, type Translate } from "../i18n";

type Props = { value: string; schema: object | null; onChange: (text: string) => void };

// The transaction as the station file holds it, in a code
// editor that marks what is not JSON line by line and, once the schema has
// arrived, completes and checks every field against it. It owns its text
// while the person types; a value from outside replaces it only when it
// differs, so the cursor is not thrown about by its own echo.
export function JsonEditor({ value, schema, onChange }: Props) {
  const host = useRef<HTMLDivElement>(null);
  const view = useRef<EditorView | null>(null);
  const language = useRef(new Compartment());
  const words = useRef(new Compartment());
  const { t } = useI18n();
  // Always the latest handler, without rebuilding the editor for it.
  const changed = useEffectEvent((text: string) => onChange(text));

  useEffect(() => {
    if (host.current === null) {
      return;
    }
    const editor = new EditorView({
      parent: host.current,
      doc: value,
      extensions: [
        basicSetup,
        language.current.of(plainJson()),
        words.current.of(phrases(t)),
        lintGutter(),
        studioTheme,
        syntaxHighlighting(studioColours),
        EditorView.updateListener.of((update) => {
          if (update.docChanged) {
            changed(update.state.doc.toString());
          }
        }),
      ],
    });
    view.current = editor;
    return () => {
      editor.destroy();
      view.current = null;
    };
    // eslint-disable-next-line react-hooks/exhaustive-deps -- created once; the text is kept in step by the effect below
  }, []);

  // The schema comes over the network after the editor is up; it replaces
  // the plain JSON support in place, with the text and the cursor untouched.
  useEffect(() => {
    view.current?.dispatch({ effects: language.current.reconfigure(schema === null ? plainJson() : jsonSchema(schema)) });
  }, [schema]);

  // The editor's own words follow the page's language.
  useEffect(() => {
    view.current?.dispatch({ effects: words.current.reconfigure(phrases(t)) });
  }, [t]);

  useEffect(() => {
    const editor = view.current;
    if (editor !== null && editor.state.doc.toString() !== value) {
      editor.dispatch({ changes: { from: 0, to: editor.state.doc.length, insert: value } });
    }
  }, [value]);

  return <div ref={host} className="h-[68vh] min-h-[28rem] overflow-hidden border border-line text-small" />;
}

// What the editor says by itself, in its gutter, its search panel and to a screen
// reader, in the page's words. Its own placeholder for a number is "$".
function phrases(t: Translate) {
  return EditorState.phrases.of({
    "Fold line": t("json.phrase.foldLine"),
    "Unfold line": t("json.phrase.unfoldLine"),
    "Folded lines": t("json.phrase.foldedLines"),
    "Unfolded lines": t("json.phrase.unfoldedLines"),
    to: t("json.phrase.to"),
    "folded code": t("json.phrase.foldedCode"),
    unfold: t("json.phrase.unfold"),
    Diagnostics: t("json.phrase.diagnostics"),
    close: t("json.phrase.close"),
    "No diagnostics": t("json.phrase.noDiagnostics"),
    "Selection deleted": t("json.phrase.selectionDeleted"),
    "Go to line": t("json.phrase.goToLine"),
    go: t("json.phrase.go"),
    "replaced match on line $": t("json.phrase.replacedOnLine", { line: "$" }),
    "replaced $ matches": t("json.phrase.replacedMatches", { number: "$" }),
    Find: t("json.phrase.find"),
    Replace: t("json.phrase.replaceWith"),
    next: t("json.phrase.next"),
    previous: t("json.phrase.previous"),
    all: t("json.phrase.all"),
    "match case": t("json.phrase.matchCase"),
    regexp: t("json.phrase.regexp"),
    "by word": t("json.phrase.byWord"),
    replace: t("json.phrase.replace"),
    "replace all": t("json.phrase.replaceAll"),
    "current match": t("json.phrase.currentMatch"),
    "on line": t("json.phrase.onLine"),
    Completions: t("json.phrase.completions"),
    "Control character": t("json.phrase.controlCharacter"),
  });
}

function plainJson() {
  return [json(), linter(jsonParseLinter())];
}

// The studio's tokens, so the editor sits in the page.
const studioTheme = EditorView.theme(
  {
    "&": { height: "100%", backgroundColor: "var(--color-ground)", color: "var(--color-text)" },
    ".cm-scroller": { fontFamily: "var(--font-mono)", fontVariantLigatures: "none", lineHeight: "var(--leading-code)" },
    ".cm-content": { caretColor: "var(--color-acid)" },
    ".cm-gutters": { backgroundColor: "var(--color-plate)", color: "var(--color-text-dim)", borderRight: "1px solid var(--color-line)" },
    ".cm-activeLine": { backgroundColor: "var(--color-plate)" },
    ".cm-activeLineGutter": { backgroundColor: "var(--color-plate-raised)", color: "var(--color-text-muted)" },
    "&.cm-focused .cm-cursor": { borderLeftColor: "var(--color-acid)" },
    "&.cm-focused > .cm-scroller > .cm-selectionLayer .cm-selectionBackground, .cm-selectionBackground": { backgroundColor: "var(--color-line)" },
    // The page's selection writes near-black for its acid field; on this line it would not read.
    "& ::selection": { color: "var(--color-text)" },
    ".cm-tooltip": { backgroundColor: "var(--color-plate)", border: "1px solid var(--color-line)", color: "var(--color-text)" },
    ".cm-foldPlaceholder": { backgroundColor: "var(--color-plate-raised)", border: "none", color: "var(--color-text-muted)" },
  },
  { dark: true },
);

// Pale tints of cyan and acid rather than the signals themselves, which keep
// their meaning on the page; no pink, because a null is not a failure.
const studioColours = HighlightStyle.define([
  { tag: tags.propertyName, color: "var(--color-text)" },
  { tag: tags.string, color: "var(--color-cyan-pale)" },
  { tag: [tags.number, tags.bool, tags.null], color: "var(--color-acid-raised)" },
  { tag: tags.punctuation, color: "var(--color-text-dim)" },
]);
