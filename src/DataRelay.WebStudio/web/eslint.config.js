// Mistakes a compiler does not catch: a promise nobody awaits, a hook called
// conditionally, an effect reading state it does not list. Type-aware rules
// read the project's own tsconfig, so they see what the build sees.
import js from "@eslint/js";
import jsxA11y from "eslint-plugin-jsx-a11y-x";
import reactHooks from "eslint-plugin-react-hooks";
import globals from "globals";
import tseslint from "typescript-eslint";

export default tseslint.config(
  { ignores: ["dist", "node_modules", "../wwwroot"] },
  js.configs.recommended,
  ...tseslint.configs.recommendedTypeChecked,
  reactHooks.configs.flat.recommended,
  // What a screen reader or a keyboard needs and the JSX already shows: a control with no name,
  // a click a key cannot give, a role used where it does not belong.
  { files: ["src/**/*.tsx"], ...jsxA11y.configs.recommended },
  {
    files: ["src/**/*.tsx"],
    rules: {
      // Starting on the field a dialog or a step is opened for is what the keyboard expects there;
      // the rule is meant for a page that takes the focus away on its own.
      "jsx-a11y-x/no-autofocus": "off",
      // A checkbox's label holds its name and, below it, a line on what it means.
      "jsx-a11y-x/label-has-associated-control": ["error", { depth: 3 }],
    },
  },
  {
    languageOptions: {
      globals: globals.browser,
      parserOptions: { projectService: true, tsconfigRootDir: import.meta.dirname },
    },
  },
  {
    // A text's size and leading come from the named sizes of index.css, the hierarchy of
    // DESIGN.md: one written by hand escapes both, and the page drifts into sizes nobody chose.
    // Tailwind's own names (text-sm, leading-none…) are refused too: their scale is taken out,
    // so such a class would build without a word and set nothing.
    files: ["src/**/*.{ts,tsx}"],
    rules: {
      // The browser's own box has none of the studio's looks, languages or tests, and blocks
      // the page while it is open: a question before a change is a ConfirmDialog (useConfirm).
      "no-restricted-globals": ["error", { name: "confirm", message: "Ask in a ConfirmDialog (useConfirm) instead of the browser's own box." }],
      "no-restricted-properties": [
        "error",
        { object: "window", property: "confirm", message: "Ask in a ConfirmDialog (useConfirm) instead of the browser's own box." },
      ],
      "no-restricted-syntax": [
        "error",
        ...[
          "Literal[value=/(^|\\s)(text|leading)-\\[/]",
          "TemplateElement[value.raw=/(^|\\s)(text|leading)-\\[/]",
          "Literal[value=/(^|\\s)(text-(xs|sm|base|lg|[0-9]?xl)|leading-(none|tight|snug|normal|relaxed|loose|[0-9]+))(\\s|$)/]",
          "TemplateElement[value.raw=/(^|\\s)(text-(xs|sm|base|lg|[0-9]?xl)|leading-(none|tight|snug|normal|relaxed|loose|[0-9]+))(\\s|$)/]",
        ].map((selector) => ({
          selector,
          message: "Use a named size of index.css (text-display, text-row…) instead of one written by hand.",
        })),
        // A colour comes from DESIGN.md's palette in index.css: Tailwind's own colours are taken
        // out, so one of their names would build without a word and paint nothing.
        ...[
          "Literal[value=/(^|[\\s:])(bg|text|border|ring|outline|fill|stroke|from|via|to|divide|decoration|caret|accent|placeholder)-((red|orange|amber|yellow|lime|green|emerald|teal|sky|blue|indigo|violet|purple|fuchsia|pink|rose|slate|gray|zinc|neutral|stone)-[0-9]|white|black|\\[(#|rgb|hsl|oklch))/]",
          "TemplateElement[value.raw=/(^|[\\s:])(bg|text|border|ring|outline|fill|stroke|from|via|to|divide|decoration|caret|accent|placeholder)-((red|orange|amber|yellow|lime|green|emerald|teal|sky|blue|indigo|violet|purple|fuchsia|pink|rose|slate|gray|zinc|neutral|stone)-[0-9]|white|black|\\[(#|rgb|hsl|oklch))/]",
        ].map((selector) => ({
          selector,
          message: "Use a colour of index.css (acid, hot, line, text-muted…) instead of Tailwind's own or one written by hand.",
        })),
        {
          selector: "Property[key.name=/^(fontSize|lineHeight)$/]:not([value.value=/^var\\(--/]), MemberExpression[property.name=/^(fontSize|lineHeight)$/]",
          message: "Use a named size of index.css, as var(--…) where code sets a style, instead of one written by hand.",
        },
      ],
    },
  },
  { files: ["eslint.config.js", "eslint.pieces.config.js", "scripts/*.mjs", "e2e/*.mjs"], extends: [tseslint.configs.disableTypeChecked] },
  { files: ["e2e/*.mjs"], languageOptions: { globals: globals.node } },
);
