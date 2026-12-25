/// <reference types="vitest/config" />
import { defineConfig, type Plugin } from "vite";
import react from "@vitejs/plugin-react";
import tailwindcss from "@tailwindcss/vite";

// In development Vite serves the page and forwards the two paths that belong
// to the engine to the .NET process. In a build it produces plain static
// files that ASP.NET Core serves itself, so there is no Node in production.
export default defineConfig({
  plugins: [react(), tailwindcss(), jsonSchemaParts()],
  build: {
    outDir: "../wwwroot",
    // The studio keeps every file here a year (BrowserSafeguards.cs): Vite
    // names each after its content, so a new build names new files.
    assetsDir: "assets",
    emptyOutDir: true,
    // Every package bundled into the page ships its licence with it; MIT and
    // Apache both ask for the notice to travel with the copy.
    license: { fileName: "third-party-notices.md" },
  },
  // The tests beside the code, and those of what each piece runs in the page,
  // in its project's page/ folder; those in e2e/ need a browser and the real
  // studio, and Playwright runs them. A component's test (.tsx) renders it in
  // a simulated DOM; the others need none and run without one.
  test: {
    dir: "../..",
    projects: [
      { extends: true, test: { name: "functions", include: ["DataRelay.WebStudio/web/src/**/*.test.ts", "*/page/**/*.test.ts"] } },
      {
        extends: true,
        test: {
          name: "components",
          include: ["DataRelay.WebStudio/web/src/**/*.test.tsx"],
          environment: "jsdom",
          setupFiles: ["src/componentSetup.ts"],
          // Typing goes through every key's events in the simulated DOM: a
          // test that takes 2 s alone passed 5 s while the whole check ran
          // beside it, and one of half a second passed 15 s on CI's Windows
          // computer, and failed for no fault of the page. A test that never
          // ends still fails.
          testTimeout: 60_000,
        },
      },
    ],
  },
  // The dependencies Vite prepares for its development server pass through
  // the same swap, so the editor behaves there as it does once built.
  optimizeDeps: { rolldownOptions: { plugins: [jsonSchemaParts()] } },
  server: {
    proxy: {
      "/api": "http://localhost:5100",
      "/hub": { target: "http://localhost:5100", ws: true },
    },
  },
});

// Three of codemirror-json-schema's modules give way to the studio's own
// (src/program/jsonSchemaParts.ts), which say why. A version of the library
// that renamed them would bring their weight back and nothing would fail:
// after updating it, compare the sizes the build prints.
function jsonSchemaParts(): Plugin {
  const swapped = new Set(["../utils/markdown", "./yaml-parser", "./json5-parser"]);
  const library = /node_modules[\\/]codemirror-json-schema[\\/]/;
  return {
    name: "json-schema-parts",
    enforce: "pre",
    resolveId(source, importer) {
      const at = importer?.search(library) ?? -1;
      // The studio's own file, beside the node_modules the library is in.
      return at >= 0 && swapped.has(source) ? `${importer!.slice(0, at)}src/program/jsonSchemaParts.ts` : null;
    },
  };
}
