// The few looks the forms share, so every page reads as one product. Their colours are
// DESIGN.md's: pink for a failure, amber for what works with less, acid for what is done.

// Their rules are in index.css, written once there rather than copied at every use.
export const field = "field";
// A cell of a table of data, dense under a mouse.
export const cell = "cell";
export const primary = "button button-primary";
// Also the look of a deletion or a stop on a page: they are not failures, and pink as a
// field is a troubled station's alone.
export const secondary = "button button-secondary";
// Only the button that confirms a deletion or a stop, inside the window that asks: pink
// outline and text, never a field.
export const danger = "button button-danger";
// A button that is only a sign, such as a window's ×: a 44px square.
export const iconButton = "icon-button";
// The × of a row in a table of data, as dense as its cells.
export const cellButton = "cell-button";
// What adds one more of something to a list, a row or a range: a dashed outline, quiet until
// pointed at, so it reads as a place for one rather than an action to take.
export const addButton =
  "inline-flex min-h-11 items-center gap-2 border border-dashed border-line px-3 text-small text-text-muted transition-colors hover:border-acid hover:text-acid";

// A line of small print under what it explains, such as a role's hint.
export const caption = "text-label text-text-dim";
// A list of facts, each name beside its value from the small breakpoint.
export const facts = "grid gap-x-4 gap-y-1 text-small sm:grid-cols-[max-content_1fr]";
// The label of a field, above it, holding its name and the field.
export const fieldLabel = "block space-y-1 text-small text-text-muted";
// A word of explanation: plain muted text, no box.
export const hint = "text-small text-text-muted";
// Worth a look, but nothing that stops a station: amber text and bar, never a field.
export const notice = "message message-notice text-small text-warn";
export const note = "message message-note text-small text-text";
// Every window over the page: on the ground inside the strong line, flat, with no shadow.
export const windowFrame = "border border-line-strong bg-ground p-6";
// The three widths of a window, so windows of a kind open alike: a question, a form, a view.
export const windowNarrow = "w-full max-w-lg";
export const windowForm = "w-full max-w-2xl";
export const windowWide = "w-full max-w-4xl";
// The new station alone: as tall as the screen, so that it never moves as devices are found.
export const windowFull = "h-full w-full max-w-[1180px]";
// The middle of a window taller than the screen allows, a ScrollBox from side to side between
// the title and the answers, which stay in sight; its edges are drawn only with more beyond them.
export const windowMiddle = "-mx-6 min-h-0 flex-1 border-y border-transparent px-6 py-2";
// A window that confirms a deletion or a stop: a pink bar along its top, a line and never a field.
export const windowDanger = "border-t-4 border-t-hot";
// A window's answers: in a row at its right, and on a phone one above the other at full width,
// the one it asks for on top; the order in the page stays Cancel first.
export const windowAnswers = "flex flex-col-reverse gap-2 sm:flex-row sm:justify-end";
// The title of every window over the page, from a new station to a confirmation.
export const windowTitle = "font-display text-window-title font-extrabold uppercase text-text";
// The badges a station's tile and a transaction's tile share, in mono beside their name.
const quietBadge = "bg-plate-raised px-2 py-0.5 text-text";
export const badge = {
  differs: "border border-cyan bg-ground px-2 py-0.5 text-cyan",
  unapproved: quietBadge,
  fileGone: quietBadge,
  problems: "bg-ground px-2 py-0.5 text-hot",
  overclock: "border border-acid bg-ground px-2 py-0.5 text-acid",
};
export const tab = (current: boolean) =>
  `-outline-offset-2 min-h-11 whitespace-nowrap border-b-2 px-3.5 text-row font-medium transition-colors ${
    current ? "border-acid font-semibold text-acid" : "border-transparent text-text-muted hover:text-text forced-colors:border-[Canvas]"
  }`;

// Forced colours drop backgrounds and rings: what is selected or active is then a line of the system's own colour.
export const forcedSelection = "forced-colors:outline-2 forced-colors:-outline-offset-2 forced-colors:outline-solid forced-colors:outline-[Highlight]";

// A language's chip, the stations' tile in small, in the top bar's menu and on My account.
export const languageChip = "tile flex min-h-20 cursor-pointer flex-col justify-between gap-2 px-3 pb-3 pt-2.5 [--cut:12px]";

// One choice of a row of them, a radio hidden inside its label: the row reads as joined
// cells, the chosen one filled acid.
export const choice =
  "-ml-px inline-flex min-h-11 min-w-16 cursor-pointer items-center justify-center border border-line px-3 font-mono text-small text-text-muted first:ml-0 has-checked:z-10 has-checked:border-acid has-checked:bg-acid has-checked:font-semibold has-checked:text-on-bright has-focus-visible:outline-2 has-focus-visible:outline-offset-2 has-focus-visible:outline-acid has-disabled:cursor-default hover:has-[:enabled:not(:checked)]:bg-plate";
