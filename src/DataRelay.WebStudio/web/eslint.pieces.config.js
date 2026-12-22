// The page's rules over what each piece runs in the page, in its project's
// page/ folder, and the contract that script keeps. ESLint reads no file
// above its configuration's folder unless named with --config from a folder
// that holds them: npm run lint runs this one from src/, so the patterns are
// relative to it.
import js from "@eslint/js";
import globals from "globals";
import tseslint from "typescript-eslint";

export default tseslint.config({
  files: ["*/page/**/*.{js,ts}", "DataRelay.Engine/Pieces/ControllerPage.d.ts"],
  extends: [js.configs.recommended, ...tseslint.configs.recommendedTypeChecked],
  languageOptions: {
    globals: globals.browser,
    // The page's project, which includes these files: none holds a tsconfig.json
    // of its own above them for a project service to find.
    parserOptions: { project: ["./tsconfig.json"], tsconfigRootDir: import.meta.dirname },
  },
});
