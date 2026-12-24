---
name: DataRelay
description: A dark working board where one thing shouts: the station that needs somebody.
colors:
  ground: "#07080e"
  plate: "#161927"
  plate-raised: "#1f2336"
  line: "#2f3450"
  line-strong: "#767c99"
  acid: "#d2ff1f"
  acid-raised: "#e2ff73"
  cyan: "#27e3ff"
  cyan-pale: "#8cf0ff"
  hot: "#ff2b5e"
  hot-raised: "#ff5a82"
  warn: "#ffb020"
  on-bright: "#0a0208"
  text: "#e9ecf7"
  text-muted: "#a0a6c1"
  text-dim: "#8c92ae"
typography:
  mark:
    fontFamily: "Barlow Condensed, system CJK face, sans-serif"
    fontSize: "clamp(3rem, calc(2.5rem + 4vw), 18rem)"
    fontWeight: 800
    lineHeight: 1
  display:
    fontFamily: "Barlow Condensed, system CJK face, sans-serif"
    fontSize: "clamp(3.5rem, 8vw, 6rem)"
    fontWeight: 800
    lineHeight: 0.95
  page-title:
    fontFamily: "Barlow Condensed, system CJK face, sans-serif"
    fontSize: "clamp(2.5rem, calc(2rem + 2vw), 3.5rem)"
    fontWeight: 800
    lineHeight: 1
  figure:
    fontFamily: "Barlow Condensed, system CJK face, sans-serif"
    fontSize: "clamp(2.25rem, 5vw, 3.625rem)"
    fontWeight: 700
    lineHeight: 1.05
  tile-title:
    fontFamily: "Barlow Condensed, system CJK face, sans-serif"
    fontSize: "2.5rem"
    fontWeight: 700
    lineHeight: 1.12
  window-title:
    fontFamily: "Barlow Condensed, system CJK face, sans-serif"
    fontSize: "clamp(1.8rem, 7vw, 2.4rem)"
    fontWeight: 800
    lineHeight: 1.1
  device-title:
    fontFamily: "Barlow Condensed, system CJK face, sans-serif"
    fontSize: "1.75rem"
    fontWeight: 700
    lineHeight: 1.05
  body:
    fontFamily: "Barlow, system CJK face, system-ui, sans-serif"
    fontSize: "1.0625rem"
    fontWeight: 600
    lineHeight: 1.375
  row:
    fontFamily: "Barlow, system CJK face, system-ui, sans-serif"
    fontSize: "0.9375rem"
    fontWeight: 500
  label:
    fontFamily: "JetBrains Mono, Consolas, system CJK face, monospace"
    fontSize: "0.8125rem"
    fontWeight: 400
rounded:
  square: "2px"
  cut: "20px"
spacing:
  tile-padding: "20px"
  tile-gap-badge: "6px"
  page-gutter: "36px"
  page-gutter-narrow: "16px"
components:
  tile:
    backgroundColor: "{colors.plate}"
    textColor: "{colors.text}"
    padding: "20px"
    minHeight: "224px"
  tile-hover:
    backgroundColor: "{colors.plate-raised}"
  tile-lit:
    backgroundColor: "{colors.hot}"
    textColor: "{colors.on-bright}"
  tile-lit-hover:
    backgroundColor: "{colors.hot-raised}"
  add-tile:
    textColor: "{colors.text-muted}"
    minHeight: "224px"
  add-tile-hover:
    textColor: "{colors.acid}"
  button-primary:
    backgroundColor: "{colors.acid}"
    textColor: "{colors.on-bright}"
    rounded: "{rounded.square}"
    padding: "6px 16px"
    height: "44px"
  button-primary-hover:
    backgroundColor: "{colors.acid-raised}"
  tab-current:
    textColor: "{colors.acid}"
    height: "44px"
  badge-differs:
    backgroundColor: "{colors.ground}"
    textColor: "{colors.cyan}"
    padding: "2px 8px"
---

# Design System: DataRelay

Scope of this record: every page of the studio, the screens before sign-in and the windows are drawn in this world, against this palette's tokens (Tailwind's own colours, `slate` included, are taken out and refused by ESLint) and the shared looks of `ui.ts`.

## Overview

**Creative North Star: "The Fault Board"**

A blue-black working board in which every station is a plate and healthy plates stay quiet. The one loud thing is a station that needs somebody: its whole tile floods hot pink, wiping across once. The look is cyberpunk as the owner chose it, held to being a working tool read at a desk, beside a line or on a panel: heavy condensed capitals, monospace for facts, flat surfaces, no glow and no scanlines.

Colour is rationed by meaning. Acid green marks life and the user's own position (connected, current tab, selection, focus, the primary button). Cyan marks what is under way. Amber marks what still works but less than it should. Hot pink belongs to failure, and to what a change took out in the audit log, and is the only colour allowed as a field. Status never relies on colour: each state has its own shape and word.

**Key Characteristics:**
- Blue-black ground, plates one step lighter, no shadows, no gradients except the flood wipe and the hazard band's stripes.
- Plates with two opposite cut corners; everything else square (2px).
- Condensed capitals for headings and figures, mono for addresses, counts, states and the top bar's person menu.
- Acid green for "you are here / alive", cyan for "in progress", hot pink for "failed".
- Four motions only: the flood on a tile that appears lit, the jolt of a lit station tile, the name that deciphers itself while a search of devices runs, and the start's mark while the studio is first asked who is there.
- Motion is the account's choice, not the computer's: the page moves by default, even where the system asks for reduced motion, and keeps still when its person switches Animations off in My account. "A still page" below means that choice. The page remembers it in the browser, so it opens as it was left before anybody signs in.

## Colors

A near-black indigo ground with four signal colours, each with a single meaning. These are the only colours there are: `index.css` takes Tailwind's own out, and the page's lint refuses one of their names or a colour written by hand.

### Primary
- **Acid Green** (`#d2ff1f`): connected mark and figure, the current tab and its underline, text selection and caret, focus outline, the primary button, the add tile's hover, Overclock wherever it shows, the count beside a list's title, an entry's target and the words a change added in the audit log, and the emblem of the Administrator and the Owner. A raised tone (`#e2ff73`) is the primary button's hover.

### Secondary
- **Signal Cyan** (`#27e3ff`): connecting, the reconnecting/offline engine link, the "differs" badge outline. Meaning: under way, not yet settled. A pale tone (`#8cf0ff`) is the code editor's strings.

### Tertiary
- **Failure Pink** (`#ff2b5e`, raised `#ff5a82` on hover): a station that needs attention (the full tile), a waiting state, failure counts and figures, problem badges, and, dimmed, what a change took out in the audit log. Text on it is the near-black `#0a0208`.

### Warning
- **Warning Amber** (`#ffb020`): something that keeps working with less than it should, such as a source of the device search that is not available. Text and outline only, never a field: a warning is not a failure, and the field stays pink's alone. Its mark is a filled amber triangle.

### Neutral
- **Blue-Black Ground** (`#07080e`): page, scrollbar track, badge backing.
- **Plate** (`#161927`): station tiles, menus; **Raised Plate** (`#1f2336`) on tile hover and quiet badges.
- **Rule Line** (`#2f3450`): header underline, rules between rows, the add tile's dashed border, scrollbar thumb, and the edge of a control that cannot be used.
- **Strong Line** (`#767c99`): the edge of what can be used (fields, cells, secondary and square buttons) and of every window, 3:1 against the ground and the plate as WCAG 1.4.11 asks of a control's boundary.
- **Text** (`#e9ecf7`), **Muted Text** (`#a0a6c1`) for secondary labels, **Dim Text** (`#8c92ae`) for the not-applied state mark.

### Named Rules
**The Failure Owns Pink Rule.** Hot pink is the colour of failure; nothing else on any page may use it as a field, and a healthy surface never wears it. One exception, since everybody reads a diff so: what a change took out in the audit log, dimmed and always struck through or signed with a minus, never at full strength.

**The Quiet Healthy Rule.** A value with nothing to report takes no colour: zero failures read in plain text, not green and not pink.

**The Not By Colour Rule.** A state is always shape plus word plus colour (filled square connected, hollow square not applied, half-filled square connecting, diamond waiting, triangle warning).

## Typography

**Display Font:** Barlow Condensed (700, 800), falling back to the system CJK face then sans-serif
**Body Font:** Barlow (400, 500, 600), then system CJK face, system-ui
**Label/Mono Font:** JetBrains Mono (variable 100-800, without ligatures: `!=` reads as the two characters written), then Consolas, system CJK face

**Character:** Tall, narrow capitals that shout at a glance from beside a machine, set against a calm text face of the same family and a technical mono for anything that is a fact. All fonts are bundled with the program; the page must run with no internet.

### Hierarchy
Each size below is a token of `index.css` (`text-display`, `text-tile-title`…) carrying its leading, and the only sizes there are: Tailwind's own scale is taken out, and the page's lint refuses a size or leading written by hand. Text stays in rem and does not grow with the screen, so the browser's zoom enlarges it; only the mark, titles and figures grow.

- **Mark** (800, clamp 3rem to 18rem, 1): the start mark, about a quarter of a large screen's width.
- **Display** (800, clamp 3.5rem to 6rem, 0.95): the stations page's title, uppercase, also on the pages shown without the studio.
- **Page title** (800, clamp 2.5rem to 3.5rem, 1, uppercase): the title of every other page after sign-in, over a rule line (`PageFrame`); smaller than Display, since these pages are read rather than watched from beside the machine.
- **Figure** (700, clamp 2.25rem to 3.625rem, 1.05, tabular figures, uppercase): the heading's large numbers beside or below the title.
- **Tile title** (700, 2.5rem, 1.12, uppercase, two lines at most): station name, also over the transaction editor, and the first start's choices; dimmed to 70% when the station is unnamed.
- **Window title** (clamp 1.8rem to 2.4rem, 1.1, uppercase): the title of every window over the page, from a new station to a confirmation, at 800, and the name the search deciphers, at 700.
- **Section title** (700, 1.875rem, 1, uppercase): the head of a part of a page, such as a form section, a station's header and settings, the search, a step of the first start or of a lost key, and the tile that adds a station; also the wordmark.
- **Block title** (1.25rem, 1.4): a block of the transaction editor and Overclock, at 700 and uppercase; a transaction's name on its tile, at 600 in the text face.
- **Device title** (700, 1.75rem, 1.05, uppercase): a found device's model on its tile.
- **Body** (600, 1.0625rem, tight leading): the failure cause printed on a lit tile, up to four lines.
- **Row** (500, 0.9375rem; 600 for the current tab): top bar tabs, and the lines of a list such as the search's sources.
- **Small** (0.875rem): the text of forms, hints and windows, beside the labels of their fields.
- **Label** (0.8125rem, the smallest text on any page, mono for facts, uppercase for state words and the top bar's person menu): addresses, counts, states, figure captions.
- Wordmark: `DATA/RELAY` in Display face, 800, Section title's size, the slash in acid, identical in every language.

### Named Rules
**The Mono For Facts Rule.** Addresses, counts, state words and the person and sign-out controls are mono; words that explain are in the text face. The count beside a list's title is part of the title, in its face and size.

Known limit, undecided: Japanese and Chinese have no Barlow glyphs, so display, text and mono all fall to the system's own face (Yu Gothic UI, Hiragino Sans, Noto Sans CJK JP; for Chinese Microsoft YaHei UI, PingFang SC, Noto Sans CJK SC). Their own characters lose the heavy condensed style; Latin text in those languages, such as station names and addresses, keeps it. This is a trial limit pending the owner, not a rule.

**The Line Break Rule.** A title too long for its column breaks at a syllable with a hyphen, in the page's language (`hyphens: auto` on every heading), and never widens the page. Japanese breaks between phrases (`word-break: auto-phrase`, where the browser offers it) and never before a small kana or a closing mark (`line-break: strict`). A count keeps its number beside its word on one line (`Count`), in every language.

## Layout

The top bar is one row where it fits: wordmark, tabs, then the person menu and the language code pushed right. Below the extra-large breakpoint the tabs drop to their own full-width row; below the small breakpoint they give way to one menu named after the page shown, in that row. The audit's pages add a row of their own under the bar while one of them is shown. Controls are at least 44px tall for touch. Page gutters are 16px, 36px from the small breakpoint. The stations grid and the transaction editor use a wide frame (max 1800px); other pages use a narrower reading column (max 72rem); both start on the top bar's left edge. Vertical rhythm in the main area is 20px between blocks.

The stations heading puts the title left and the figures right (right-aligned from the small breakpoint, wrapping below the title where they do not fit): connected over total, stations needing attention (only when above zero), failed runs, the engine link. Each caption sits under its figure. Below, an auto-filling grid of tiles to the page edge, minimum height 176px (224px from the small breakpoint), the add tile always last. For whoever may set the databases, they stand in a column of 21rem at the grid's right, behind a vertical rule line; below the extra-large breakpoint the column goes under the grid, over a horizontal one.

## Elevation & Depth

Flat. Depth is tonal: ground, plate, raised plate on hover. There are no shadows and no glow. The only layering device is the tile's own focus and selection line, drawn inside the tile as a smaller cut shape stacked over a larger one so the line follows the cuts. The language menu sits over the page on a cut plate, nothing more.

### Named Rules
**The Flat Plate Rule.** Surfaces separate by tone and a one-pixel rule, never by shadow or blur.

## Shapes

Corners are cut or square, never soft. A tile has two opposite 20px cut corners (top right and bottom left) made with a clip path, which also clips anything drawn outside it; focus and selection are therefore an inner line, 4px to 6px inside the edge, in acid. Windows' forced colours drop every background and shadow, so there a tile is edged with a 1px line of the system's text colour, and a selection anywhere (tile, card, list item, menu option) is a line of the system's highlight colour (`forcedSelection` in `ui.ts`); a focus that hides the browser's outline does it with `outline-hidden`, which forced colours paint, never with `outline-none`. Every other element is square; Tailwind's medium to 2xl radii are all set to 2px, so pages not yet redrawn stay square as well. The add tile is the counter-form: a tile's size and two cut corners in a dashed rule-line outline, not a plate, "a place for one". Status marks are 12px squares and a diamond.

## Components

### Station tile
Plate with cut corners, 20px padding. Station name, then the address in mono (or the no-address text), then on a lit tile the failure cause, then badges, then at the bottom the status mark and word, and a mono line with transaction count and failure count. The station's name is a link stretched over the whole tile: one click, a tap or Enter opens the station, and a new tab opens as from any link; nothing is selected first. Hover raises the plate; keyboard focus draws the acid inner line (near-black on a lit tile). The rest of the tile describes the link, so a screen reader hears the state with the name. The short words that keep their whole form as a title on pointing (the transaction count, Overclock, warnings) stand above the link. Below the small breakpoint the heading's figures stand two by two. A transaction is a row of its station's ledger, not a tile.

### Lit tile
A station needing attention: hot pink field, near-black text, the cause stated, an "open" hint at the right of the status row. It enters with a 320ms left-to-right wipe; at rest it is a plain colour, which a contrast checker can measure, as the wipe's gradient is not; on a still page there is no animation. While it stays lit, a station's tile jolts every 4 to 8 seconds, the gap drawn afresh each time so tiles lit together never beat as one: for under half a second its cause is garbled into block characters, its text splits into cyan and amber channels and a few blocks of it jump aside, some in cyan, acid or near-black. The jolt is drawn on copies over the tile, hidden from screen readers, so what is read and clicked never changes; no field changes colour whole, so it never flashes; on a still page it does not jolt. Selection line is near-black on this field. Hover lightens to the raised pink.

### Status mark
Square or diamond plus a mono uppercase word: Connected a filled acid square with muted word; Connecting a cyan hollow square half-filled; Waiting a hot diamond; Not applied a hollow dim square; Unavailable, for something that is missing but does not stop the work, a filled amber triangle with an amber word. On a lit tile the mark takes the tile's text colour.

### Badges
Small mono tags (2px 8px), the same on a station's tile and a transaction's row (`badge` in `ui.ts`). Differs: ground fill, cyan text and outline. Waiting for approval and File gone: raised plate, light text. Problems: ground fill, hot text. Overclock, on a transaction's row: ground fill, acid text and outline, with its interval ("Overclock 10 ms", the unit in lower case); on a station's tile it is a count in acid mono beside the transaction count ("1 OC").

### Run outcome
The last run of a transaction, as a mark and a mono uppercase word with no plate, in its column of the station's ledger. Succeeded a filled acid square with a muted word, as Connected; Running a half-filled cyan square; Failed a hot diamond; Superseded, a run replaced by a newer start, an amber triangle; None a hollow dim square. A transaction not running says so in the same column, in dim mono.

### Add station tile
The skeleton of a tile of its grid: a dashed rule-line outline with the tile's cut corners, its name in the grid's title type after an acid plus, three dark bars where the facts go and a hollow square with To be filled in where the state goes; hover turns border and text acid. While there is no station it stands alone in the grid, under one muted sentence that says what a station is. Whoever may not add one sees instead a hollow dim square with No station yet in mono capitals, and who adds them; with no station the head keeps only the engine link, since 0/0 and no failed run say nothing at that size.

### Windows
Every window over the page, from a new station to a confirmation, lies on the ground inside a strong-line border (`windowFrame` in `ui.ts`), with no shadow, over a veil of the ground at 85% across the page, and opens with its title in Window title type. One taller than the screen allows scrolls only between its title and its answers, which stay in sight. Whatever scrolls in a box of its own (`ScrollBox`) draws a strong line, from side to side, at an edge with more beyond it, and none once that end is reached: a line as sharp as every other, never a glow. A window that confirms a deletion or a stop (Delete, Take offline, Remove, Distrust, Discard, Stop copying) confirms with the danger button.

### New station window
On the ground inside a strong-line border, as tall as the page allows in both its steps, so that devices arriving never move it. Title in Window title type, a 44px square × at the right, then the two steps drawn as the top bar's tabs. There is no cancel button: the × closes it.

The second step is one link read left to right (top to bottom on a phone): the PLC's card, the device's plate or, entered by hand, a dashed skeleton of the same height with its address the one fact, its address editable in place; then the cable, a dashed cyan line with the protocol in a cyan outline on the ground; then the new station in a dashed outline, its name and the kind of PLC as a row of choices, with the full-width primary Create button outside it. The protocol on the cable is a button showing the choice set under its name; it opens, under it, the choices the PLC offers (all of them, with a line saying so, when it did not answer), the one set outlined in acid on plate. A choice that protects the link carries its level: three bars, as many lit in acid as its level, and the level in mono capitals.

### Search of devices
While the search runs, the head shows the deciphering name in the window title's size, each name coming out of cyan noise and settling in acid, one line in mono for what is being tried, the count of devices as a figure, acid above zero, and a 44px square that stops the search (a square) or repeats it (a triangle). Once it ends, the name's line says how many devices were found, acid above zero, and the figure goes, so the last name never reads as the device chosen. Below, a 4px bar, cyan on plate while the search runs and dim once it is over, with the percentage in mono at its end. The name and the line are cut where they do not fit, so the head's height never changes.

The deciphering is the third motion: cyan characters run while addresses are tried; a device found is spelt letter by letter, then stands whole in acid for a second. It moves only while a search runs, and never on a still page, where the last device found is shown whole.

Sources are rows between rule lines: status mark, name in mono, what it is in the text face, and at the right the result in mono capitals. A source that is not available has the amber triangle, its name in amber and the result in an amber outline on the ground, with a square "?" that opens the reason under the row. Adding a range is a dashed button.

### Device tile
A station tile's plate and cuts. Model in condensed capitals, order number and facts in mono, then the state as mark and word, and where the facts come from in dim mono. One a station can be made for is a button, with a filled acid square. The others are dimmed to 60% and not clickable, with a hollow square and the reason, or the cyan outlined "used by" badge. The add tile's form, always last, enters a station by hand.

### Start mark
The fourth motion, over the page while the studio is first asked who is there: `DATA/RELAY` in the Display face, growing with the screen (from 3rem to 18rem, about a quarter of its width on a large one), runs as cyan noise, with no slash in it; once the studio has answered, the letters are spelt left to right and the slash arrives last, in acid, as the wordmark rests. It always plays whole, about 600 ms, even when the answer comes at once, but once in a tab: a reload shows the page at once. A click or a key skips it once the studio has answered. While nothing answers, the noise stops on the whole name above the line that says so. On a still page there is no mark and no wait.

### Role emblem
One line-drawn sign for each role, 18px on a 28px plate (`RoleEmblem`): an eye for the Observer, a turning arrow for the Operator, a shield for the Maintainer, two joined blocks for the Integrator, a key for the Administrator, a crown for the Owner, a written page for the Auditor. The plate has the tile's two cut corners, 7px, raised with light lines, or acid with near-black ones for the Administrator and the Owner, who are over the installation. The Auditor, apart from the ladder, has a square strong-line outline and no plate. It stands before the role's name wherever the page says a role (the top bar, the Users ledgers, the role choice, My account) and never in its place, since a drawing has to be learnt. The audit log shows none: it does not keep the role a person had then.

### Top bar
Wordmark, tabs, controls. Five tabs at most: Stations, PLC certificates, Users, Audit and Backup, each offered only to whoever may use it. Audit holds three pages (log, copy, aliases), named on the row under the bar when the person has more than one; My account and Sign out are in the menu under the person's name, in mono capitals between the emblem of their role and its name in muted, acid while My account is shown. On a phone the tabs are one menu, its button in the current tab's acid with its underline, named after the page shown. Each menu is a list of plain buttons on the ground inside the strong line, closed by Escape, a click elsewhere or the focus leaving. Tabs are muted text with a transparent 2px underline; the current tab is acid, semibold, with an acid underline; hover brightens to text. The language control in the bar is a small cut chip: the two-letter code in condensed capitals and a square for each language, the one shown in acid. It opens a menu, a cut plate holding the languages as cut chips three across, each the code in condensed capitals over the name in its own script and Row text, semibold; the language shown is a field of acid with the near-black text, the one the arrows or the pointer are on is a step lighter than the others. The code is never translated by the browser. A language that does not load is said under the button as a notice. The person's name is cut with an ellipsis past 10rem, 16rem from the large breakpoint, and sooner on a phone or beside the tabs, where the bar has no room for it. Below the medium breakpoint the role's name leaves the bar, and the whole name and the role stand at the head of the menu.

### Page frame and form sections
Every page after sign-in but the stations' own opens with its head (`PageFrame`), on the top bar's edge: the way back (small muted text, 44px under a finger) where there is a page above, then the title in Page title type with its status under it (a mark and a sentence or two) and its actions at the right (at most one primary; where they would leave the title less than 20rem they go under it, on a row of their own, and below the small breakpoint they stack at full width), then the page's sentence in muted text of at most 65 characters a line. The head stands over a rule line; a thing with a living state, a station, draws it instead as a tile with two cuts (see Station page). A part of a page that is not a list is a form section (`FormSection`), with no plate: a rule line across the content, the title in Section title type, at most a sentence or two in muted text, then the fields in one column (24px apart, at most 36rem wide unless the content reads across the page, such as lines of a log) and the actions under the last field, on the left. Sections stand 48px apart, twice the space inside one; two parallel sections (take a snapshot, restore one) sit side by side from the large breakpoint. A field is as wide as what it holds: a number of milliseconds is 8rem with its unit beside it.

### Station page
The head is the station's tile grown to the page: plate with two cuts, the name in Page title type (dimmed to 70% when unnamed), the address in mono under it, then the status mark and word with how long it has stood so, the badges on a row of their own, so they stand still while the time counts, and under them one sentence on the file against what runs ("The running configuration matches this file." in muted text where nothing is left to apply, which offers no Apply; the errors that hold Apply, in hot; with four eyes on, whose approval is waited for, in plain text, or who gave it and when, in muted). A station that needs somebody lights the head pink by the tile's own rule: near-black text, and the cause in a block of its own under the status, Body type at 500, at most 80 characters a line and cut at four lines, with a "Show all" underlined button that opens it whole. The pink crosses the head with the tile's 320ms wipe only when the station comes to need somebody while its page is open; entering the page of a station already in trouble shows it lit at once; none on a still page. Actions, at the right: Settings, Versions, Compare (only with differences), then the one primary, Apply where there is something to apply, or, while the file waits for an approval, Review and approve for whoever may give it (in place of Compare, since it opens the same window with Approve as its primary) and Save it again where nobody is known to have saved it, else Retry now while the station waits for its PLC (secondary when one of those is there); Take offline stands apart from them in the upper corner, across from the name; below the small breakpoint it is the last, behind a horizontal rule. On a phone the cause comes before the actions, which follow at full width: why before what to do. Delete is the last section of the settings, and on the page only for a file that will not open, which has no settings. On the pink field the buttons take the near-black: the primary a near-black field with pink text (5.6:1, 7.1:1 against the raised pink under the pointer), a secondary a near-black line and text (the same 5.6:1, so its edge passes 3:1), one that cannot be used a dashed near-black line; the focus there is a near-black line, 5.6:1 against the pink, since acid on pink stands at 3.1:1, on the edge of the threshold. Under the head, the transactions in a ledger, and last a dashed 44px row that adds one. The settings close with one row holding Save, which is held at the bottom of the window on the ground over a strong line while something is left to save, saying so (or which fields to fix first); meanwhile a field brought into view stops above it, so the focus is never under the bar.

### Ledger
A list of like things read across (`Ledger`): a Section title with the count beside it in the same type, in acid, then a table with no plate, its column names in dim uppercase Label type over a rule line, rows of at least 44px between rule lines, rising to the plate under the pointer. Text columns on the left; figures in mono with tabular numbers on the right; a missing figure is a dim dash. One column, the widest by nature, takes what the table has to spare, and the others stay as wide as their contents, so a row's facts stand together. A row that opens something is opened by one click anywhere on it: the first cell's name is the button, stretched over the row, and any badge that is a button of its own sits above it. Below the extra-large breakpoint, where seven columns no longer fit, each row folds into lines (name and outcome, then what it does, then its figures, each with its word), and the column names go. On a station's page its columns are the transaction with its badges, the start and procedure with the last error under them in hot, the last outcome, the last run, its duration, the runs and the failed runs (hot above zero).

### Users page
A Page frame with New service account (secondary) and New user (primary) at the right; no form on the page. First a cut tile on the plate, Four eyes, one cell as the Backup page's: a dim mono heading, then a mark and a word in Section title capitals (an acid square On, an amber triangle On where fewer than two people can approve, a hollow dim square Off, a pink diamond Not read), then its sentences and how many can approve, in amber below two; an owner has Turn on or Turn off beside the word, secondary, which asks first, and anybody else reads that only an owner does. Then two ledgers, People then Service accounts, each in name order: the name, then the role's emblem and its name, and the permissions on top of it in muted. "you" beside one's own name and a service account's key count in dim mono Label type. While the data key is under the administrators' passwords a last column says, in mono uppercase, Unlocks in acid or From next sign-in in muted. Below the extra-large breakpoint a row folds into the name, then the role and the permissions, then the data key's sentence. From eight accounts a search field stands above the ledgers.

An account the person does not manage (their own, a peer's, a higher one) is a row to read, its name plain text. A click on any other row opens the account's window (at most 85% of the viewport tall, its middle scrolling): the name as its title with the kind under it and the data key's sentence (acid when it unlocks), then the sections Role and permissions (with Save role and permissions, the window's one primary), Password for another person or API keys for a system, and Delete the account with what it means; the server's answer, a refusal or Saved., stands above Close at the foot, always in sight. The window opens on its title, never on the first role. A service account's keys are rows between rule lines with Revoke; a new key shows once above them as a note, the key in mono on the plate with Copy. A service account just made opens here, on its first key's purpose.

### Audit pages
The log opens on its integrity tile, a cut tile on the plate with two halves (stacked on a phone): Chain and Copy, each a dim mono Label, then a mark and a word in Section title capitals (acid square Intact, half mark Checking, pink diamond Broken or Not checked; for the copy acid square Copying, cyan half Connecting, amber triangle Not copied or Lost), then its sentence and figures. A broken chain draws the hazard band across the tile's top and lists each problem by file and line in pink, the place in mono; Check again stands beside the chain's word, and whoever may set the copy up gets an acid link to it. The filters stand in one row on the ground from the extra-large breakpoint, labels above; on a phone they fold behind one Filters button that says how many are in force. The entries stand under the day they were written on, in Block title capitals, as rows between rule lines: the time in mono; the action as the row's button, the target in acid mono and the reason in muted beside it; at the right, in dim mono, who (with the way in when it is not a person signed in) and the entry's number, then a + or − in a 20px square of strong line. Sign-ins and sign-outs are lower and muted, a refusal or a failure has its action in pink. Under the action, one mono line for each change, read without opening anything: the field in muted, then the value with what both sides share written once, what went out struck through on dimmed pink (40%) and what came in semibold on acid. A value of many lines is a count in outlined tags ("−2 lines", "+5 lines"), and past six changes the row says how many more there are. A click opens the rest under the row on the plate: who with the address, target, reason, detail, and each long value line by line in a box that scrolls, a − on pink at 15%, a + on acid at 10%; several rows may stay open. An altered entry has a pink diamond before its action, a 2px pink rule at its left and its sentence in pink under the action. On a phone the time and who share the first line, over the action. The copy page puts the copy's mark, word and sentence under its title; the certificate loads through a secondary button of ours (the browser's file control stays hidden but reached by Tab, the ring on the button, the chosen file named beside it), and Stop copying stands last in a section of its own with what it means. The aliases page has its own page frame, as every other page: its field grows with the lines pasted, up to 24rem, the warning beside Resolve, and the result's count as mark and mono words (an acid square when some were resolved, a hollow dim square when none was) beside Copy, over the lines in a box no taller than 60% of the screen, which breaks a line at a space before it breaks inside an alias.

### Certificate page
The PLC certificates page says under its title how many wait for a decision (amber triangle and Pending while one does, an acid square and None pending when none does) and how many are trusted, in dim mono. Those waiting come first, each a cut tile on the plate: the amber triangle and Pending, the certificate's name in Block title at 600, who presented it, then its facts and both fingerprints, with Trust (primary) and Discard at the right, full width on a phone. The trusted follow in a ledger (Name as the row's button with the + or − square, Presented by, Valid until, SHA-1, Stop trusting at the row's end), whose open row lays every fact on the plate under it; DataRelay's own certificates close the page in a ledger of their own, protocol and key type in the first column. A fingerprint is mono at Small, its byte pairs joined by colons as tools print them, with a margin after every fourth byte so the eye keeps its place: the margin is not a character, so a copy takes the plain colon form, and a line breaks only between groups. Dates outside a certificate's own carry a pink diamond and their word; a missing revocation list, the amber triangle and what to do. The windows that trust, discard or stop trusting repeat both fingerprints under their consequence.

### Databases column
Beside the stations, a Section title with the count, then rows between rule lines on the ground, no plate, so a station that needs somebody stays the one loud thing: the name in mono as the row's button, stretched over the row, then the mark and word of its state (an acid square Online, a cyan half Checking, an amber triangle Not set, a pink diamond for each way of not answering), server and database in mono, and who uses it. A dashed Add database closes the column. Its window opens on the name in mono, keeps its case, says the state in full, what to do about it and the driver's message in dim mono, with Check now; then the connection, by fields or as one string, both as rows of joined choices, with Test connection under the last field and its answer below it; a password never comes back, so its field starts empty; its removal stands last in a section of its own. While the data key is locked or will not open, the column's head says so with the amber triangle, and Add database and Save cannot be used.

### Backup and account pages
The Backup page opens on a cut tile on the plate, a cell for each part the person may use (three across from the large breakpoint, two from the small one, stacked on a phone): Snapshot, Key copy and Key passwords, each a dim mono heading, then a mark and a word in Section title capitals (acid square Up to date; amber triangle Due, Never made or Key unavailable; for the key passwords an acid square On or a dim hollow square Off), then its sentence and when the last was made. Turning key passwords on or off is a secondary button beside its word, since the page's one primary is Take a snapshot. A restore waiting for the restart is a cut tile of its own over the forms, with the amber triangle and Restart pending (a pink diamond when the waiting file will not open), what the file holds as facts and Discard it. The forms stand in one grid of two columns from the large breakpoint, so every field has the same width. Every field is named above it. A file is chosen with a secondary button of ours over the browser's hidden control, the field's name above it and the chosen file's name beside it in mono; the window that confirms a restore repeats that name. A new password's rules stand under its two fields in one run of short items, a met one in acid with a check, the others muted with a cross, said with the first field to a screen reader. Every new password reads so, on every page, window and screen before sign-in (`PasswordPair`): an account's has one rule, its length, with a line of advice in caption under it, and the button that sends it cannot be used until the server would take it. My account puts the person's name in mono under the title, then the role they hold, Administrator and Owner in acid, and each permission on top of it, each with what it allows in muted under it. Then the language, with no menu: the chips of the top bar's language menu lie on the page three across, the one shown a field of acid, and one click changes it; the focus is a line inside the chip, acid, near-black on the acid one. Then whether the page moves, and the password, the current one first.

### Station versions
A Page frame whose way back is the station, with a ledger under it, the newest version first: the version as the row's button, with an acid square and Running beside the one that runs, when in mono, the reason with "From version 3" in muted under it when somebody went back to one and "Approved by" where somebody did, and who. A version whose file will not open is a dim name with no button and its sentence in hot. The row opens the comparison window: the version's name, the count of differences in mono, what it is compared with as joined segments (Running, On disk) where there are both, then the fields, what is there now on the left and the version on the right. Go back to this version is its primary, beside Close, only for whoever may apply and never on the version that runs; it opens the window that asks for the reason.

### Transaction editor heading
No plate: on the ground, closed by a rule line, like the top bar. The name in the tile title's type, wrapped rather than cut and dimmed to 70% when unnamed, with Save (primary, at least 44px tall) at the right, its one action; Delete (secondary, since a deletion is not a failure) waits at the foot of the page under a rule line, seldom what one came for. Under it the state as mark and mono word: Saved is a filled dim square, Unsaved a half-filled cyan square, Read only a hollow dim square. Beside the word, one sentence in the text face says what saving does or why nothing can be changed. A station's settings that cannot be changed say it the same way under their title. Then the List and JSON choice, drawn as the top bar's tabs, offered only where the program can be saved. Messages come below the rule line, so neither they nor the state move the heading's parts.

### Transaction editor steps
One continuous list on the ground, no plates. A vertical rail of rule line runs from the start to the answer through a line-drawn sign for each block (a rising edge for the start, `:=` for a set, a database for an execute, a return arrow for the answer); rows are separated by rule lines. Each row shows a chevron, the block's name in condensed capitals and its summary in mono. An open row has an acid sign and name and a chevron pointing down, and its form lies below it on the ground. A problem turns the sign hot pink and its message starts with a diamond; a warning's message starts with a hollow square. Move and remove are bare signs at the row's right, 44px tall (and 44px wide under a finger); the pointer raises the whole row to the plate, signs included. The add row stands just above the answer, where a new step is inserted, with dashed buttons like the add tile. A wide table in a form scrolls within the form, so the page never scrolls sideways; below the small breakpoint each row becomes a block of its fields, each named above it, closed by a rule line with its × at the right. Add a row and Import from a file stand in one row of dashed buttons (`addButton`) under the table; the import's choices open below them on the plate. The start condition is a tree: each block stands behind a strong rule line on its left, its parts indented under it, with no box and no padding on its right, so each level costs a phone little; the address field is as wide as a phone's column allows and at least 18rem from the small breakpoint.

### PLC panel
A flat plate beside the steps, square because it scrolls, with the same heading as a step: chevron and condensed capitals. Each PLC is a row between rule lines with its name, status mark and mono word: Reachable a filled acid square, Unreachable a dim diamond (here it only means the tags cannot be browsed: pink stays with the station that needs somebody), no address a hollow dim square. Its tree hangs from a rail of rule line, in mono: name left, type right, a drawn plus at the end. A row is 32px tall, 44px on coarse pointers. A string whose length is unknown shows its type underlined with dashes, as something still to fill in. What the panel has to say opens with a mark, as a step's findings do: a filled acid square when done, a hollow square when in part, a diamond when refused. Below the large breakpoint the panel follows the steps and opens closed, far from the tables it fills and where a touch cannot drag.

### Code editor
The JSON view sits on the ground, with plate gutters and a plate active line, in the mono face; caret in acid. Keys are plain text and punctuation is muted. Strings are pale cyan, and numbers, booleans and null are pale acid. Pink is never used: a null is not a failure.

### Hazard band
A 10px band of hot pink and ground stripes at 45 degrees, right under the top bar's rule line, across the whole width. It appears while DataRelay as a whole is stopped (the data key will not open or cannot be reached), and goes once it is ready to restart; the same band crosses the top of the audit's integrity tile while the chain is broken. The stripes use failure's colour without making a field of it, so the text below stays on the ground. It does not move.

### Overclock
Under the start condition's form, after a rule line: a square switch (a 44×24 track, a square thumb; off a rule-line outline and dim thumb, on an acid track and near-black thumb) with "Overclock" in condensed capitals, acid when on. On, four joined square segments for 5, 10, 20 and 50 ms in mono, the chosen one filled acid with near-black text, then the hazard band's form in acid and ground (10px), and below it the warning: a condensed capital heading in acid, the reads a second in mono, and what it costs as a short list in the text face with acid markers. Off, one muted sentence says what the start does instead. Acid, never pink: polling the PLC harder is a choice, not a failure. The start's row shows "Overclock 10 ms" in acid after its summary.

### Sign-in
The sign-in and the first account's form, on the screens before sign-in in a wider column (72rem): from the large breakpoint the name drawn large on the left, `DATA/` over `RELAY` in Mark type with the slash in acid, only drawn, and the form on the right on a cut plate (22px cuts): the title in Page title type, its sentence in muted text, the fields named inside, and the primary across the plate. Below the large breakpoint the name gives way and the plate holds the column.

### Lost-key page
The page served instead of the studio while the data key will not open. A bar with the wordmark and the language code, then the hazard band. Below, in a reading column, the title in Display type, the state as mark and mono word (a hot diamond for Stopped, a filled acid square once ready to restart) and one paragraph. The key file and the account DataRelay runs as are a plate with cut corners, label and value in mono. The ways out follow on a rail of rule line, as the transaction editor's steps do, in the order they are worth trying: bring the key back, the code from the data folder, put the key back from a key copy, start over. The first step's sign is a filled acid square, the others hollow. Starting over is the last resort: its heading is muted and its button secondary. Every path or folder stands on a line of its own, mono on a plate with a rule-line border, never inside a sentence.

### Buttons and fields
The shared form looks: their names are in `ui.ts`, their rules in `index.css`. Every button and field is at least 44px tall, with 2px corners.
- **Sign**: every button with a word has a line-drawn sign before it, 16px in the colour of the word (`Button`, which asks for one; the drawings are in `Glyph.tsx`), so what it does can be guessed in a language one cannot read. The word always stays. One sign means one thing on every page: a floppy disk saves, a bin deletes, an × leaves with nothing done, a power mark takes offline, a circling arrow tries again; the button that confirms in a window has the sign of the one that opened it. Tabs and links in a sentence have none.
- **Primary**: acid fill, near-black semibold text, hover to the raised acid. At most one per place.
- **Secondary**: a strong-line border and text-coloured text, hover on the raised plate. It is also the look of a deletion or a stop on a page, which are not failures.
- **Danger**: hot pink outline and semibold text on the ground, never a field; only the button that confirms a deletion or a stop, inside the window that asks.
- **Disabled**, any of them: no fill, a rule-line border and dim text, never faded acid, which would still read as the action to take.
- **Square**: a 44px square with a strong-line border holding a sign, such as a window's × or the search's stop.
- **Field**: plate, strong-line border, text-coloured text; its focus turns the border acid. Its name stands above it in muted Small text, never only as a placeholder, which goes once something is typed; a new password typed twice names both fields so.
- **Field named inside** (`field-float`): on the screens before sign-in only. Ground, strong-line border, 56px tall; its name sits inside where the text goes, in dim text, and rises to the top corner in mono uppercase Label type once the field has the focus (acid) or a value (muted). It is still the field's label, never a placeholder.
- **Role choice**: one row per role the person may give, in the ladder's order with the Auditor last, the whole row a 44px target, a 20px native radio in acid (`accent-acid`), the role's emblem, its name in text and what it allows in muted beside it (under it on a phone). The permissions that add to the chosen role follow behind a strong rule, as rows of the same form with a native box, and are not there when none does. Each group stands under a dim uppercase Label legend.
- **Cell and cell button**: the dense form of a field and of a row's ×, in a table of data such as a step's tags: 32px under a mouse, 44px under a finger (the `finger` variant of `index.css`: a coarse pointer, or a phone's width whatever the pointer), so a table of twenty tags does not double the editor's height at a desk. Nowhere else; the same variant raises the way back, the rows' names and the step's signs to 44px.

### Messages
What a page says about something, from `ui.ts` and `Problem.tsx`: no box, a 4px bar on the left and a mark of its kind before the first line, never a field. A problem is hot pink with a diamond, also an alert for a screen reader; a notice of what works with less is Warning Amber with a triangle; a note of something done is plain text with an acid bar and square. Under forced colours the mark keeps its shape in the system's text colour. A hint is plain muted text, with no bar and no mark. A message runs at most about 75 characters a line, whatever the width of its column. The notices the studio says over every page stand under the page's title, the stations home's too; the one of a restore waiting for the restart ends on an underlined Open Backup. Wherever the page waits for something it says so one way: a hollow dim square and the words in mono Label, muted.

## Do's and Don'ts

### Do:
- **Do** reserve `#ff2b5e` for failure and fill a tile with it only when the station needs somebody.
- **Do** give every state a shape and a word as well as a colour.
- **Do** use acid green for current position, selection, focus and the single primary action.
- **Do** set addresses, counts and states in mono and headings in the condensed capitals.
- **Do** keep plates flat and separate by tone; use cut corners for plates, 2px square elsewhere.
- **Do** keep the four motions non-essential and off on a still page.

### Don't:
- **Don't** use hot pink as a field for anything but a failing station, and dimmed for what a change took out in the audit log.
- **Don't** add glow, scanlines, blur or shadows.
- **Don't** round corners softly or add a mascot.
- **Don't** colour a zero or a healthy value.
- **Don't** treat the pages not yet redrawn, or the `slate` names they use, as the reference for new surfaces.

