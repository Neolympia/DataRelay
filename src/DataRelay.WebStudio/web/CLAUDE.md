# The studio's page (React + Vite + Tailwind)

- **Every visible text goes through `t()`** and is added in all six
  languages (`src/i18n/de|en|es|it|ja|zh.ts`), starting from `en.ts`, the
  reference: the build fails if a language lacks a key or has a wrong one.
  Only English travels in the page; the others are files of their own,
  loaded by `loadCatalogue` when chosen (`src/i18n/core.ts`).
  Plurals as an object `{ one, other }` (Japanese and Chinese: `other`
  only); values with placeholders `{name}`; numbers, units and times are
  written by `Intl`.
- **A key is written out whole, never composed** (`t(`role.${role}`)` is
  refused by `scripts/leftover-guards.mjs`): a family of keys is a table
  `Record<Union, Key>` next to the union of its values, so the type forces one
  entry per value and the guard sees every key. A value the server sends has
  its list in the page, kept equal to the server's by `PageValuesTest`.
- **The server's refusals are kept as they arrive** (`Refused`) and
  translated when shown (`useRefusal`), so they follow a change of language.
  A new server code is added as a key in every language.
- **Every call to the API goes through `studioFetch()`** in `access.ts`
  (`send()` for changes, `read()` for reads), which adds the `X-DataRelay`
  header, without which the server refuses, reads included, and the
  session's proof, without which the cookie is nobody's. `access.test.ts`
  fails if another module calls `fetch()` itself.
- Tabs are shown by the user's capabilities (`Shell`, `App`), never by the
  role's name.
- A new password is always asked for twice (`PasswordPair`).
- **Every dialog is a `Modal`**, the browser's own modal `<dialog>`: it keeps
  the focus inside and gives it back. The field it opens on is marked
  `data-autofocus`, since React's `autoFocus` runs while it is still closed.
- **Accessibility is checked by machines twice**: `jsx-a11y-x` in ESLint, and
  axe against WCAG 2.2 AA in the browser tests (`accessibility.spec.ts` in `e2e/`),
  on the pages, the screens before signing in, the windows and a problem
  shown; the same file walks the studio with Tab alone and fails a stop that
  looks the same with the focus. A page added to the studio is added there.
- **A failure the page shows is a `Problem`**, an alert a screen reader says
  as it appears. The plant's changes are said by `LiveNews`, a status hidden
  from the eye, at most once every five seconds: what counts as one is in
  `news.ts`, and a single run never does.
- Colours, fonts and corners come from the tokens in `src/index.css`; `DESIGN.md`
  at the repository's root says what each is for.
- **The page names no piece.** What only a controller knows (its addresses,
  its tool's files) is its script for the page, in its project's `page/`
  folder, plain JavaScript typed by its comments (contract:
  `src/DataRelay.Engine/Pieces/ControllerPage.d.ts`); the catalog says which
  controllers have one and `controllerPage` loads it from the studio. The
  texts it needs stay in `en.ts`, in words of no piece ("Import from a file",
  never the name of a piece's own tool). The page's build, lint, format and
  tests cover those folders too (`package.json`, `vite.config.ts`). The browser tests of a piece's
  script run from here, against the real studio, in a file named after the
  piece, its name first (`scripts/piece-guards.mjs` leaves those files to
  their piece).
- No new library without a reason agreed with the maintainer.
- Before closing: `scripts/check.sh web` from the repository's root (build
  with type check, ESLint, Prettier, knip, Vitest). ESLint fails only on new
  findings: those already there are listed in `eslint-suppressions.json`.
  Prettier fails on a file not in its layout: `npm run format` writes them
  all. knip does not see what is loaded by name (the page loaded on demand,
  the translation keys): before removing something it reports, search for
  the name and build.
- A component's test (`.test.tsx`) renders it in jsdom with Testing Library:
  `show()` gives it its texts in English, `serve()` answers its requests as
  the studio would, one answer per method and path (`src/testing.tsx`). What
  only a real browser does (layout, CodeMirror, focus across frames) stays
  in `e2e/`.
- The browser tests are in `e2e/` (Playwright, Chromium and Firefox), run by
  `scripts/check.sh browser`: they start the real studio on a fresh
  installation, at port 5100, which must be free. They find elements by role
  and by the English texts of `en.ts`; CodeMirror's parts,
  which have no roles or texts of ours, by their own classes and labels.
