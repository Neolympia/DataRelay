const paths = {
  // The steps of a program.
  // A rising edge: a run starts when the condition passes from false to true.
  start: "M1 12.5h5.5v-9H15",
  variables: "M6 2H4v4L2 8l2 2v4h2M10 2h2v4l2 2-2 2v4h-2",
  // Into the program or out of it, over the line that stands for the PLC.
  read: "M8 1.5V10M4 6l4 4 4-4M2 14h12",
  readAll: "M8 1V8M4.5 4.5 8 8l3.5-3.5M2 11.5h12M2 14.5h12",
  // A database, where the stored procedure runs.
  execute: "M3 4c0-2 10-2 10 0v8c0 2-10 2-10 0zM3 4c0 2 10 2 10 0",
  // The assignment as SCL writes it, the language of who programs the PLC.
  set: "M3 5v1M3 10v1M7 5.5h7M7 10.5h7",
  write: "M8 11V2.5M4 6l4-4 4 4M2 14h12",
  writeAll: "M8 8V1.5M4.5 5 8 1.5 11.5 5M2 11.5h12M2 14.5h12",
  // The answer goes back to the PLC.
  end: "M13 3v6H3.5M7 5.5 3.5 9 7 12.5",
  unknown: "M5 5.5C5 2 11 2 11 5.5 11 8 8 8 8 10.5M8 13v1",
  add: "M8 2.5v11M2.5 8h11",
  up: "M3 10.5 8 5.5l5 5",
  down: "M3 5.5 8 10.5l5-5",
  closed: "M5.5 3l5 5-5 5",

  // What a button does. One sign means one thing on every page, whatever the language.
  // Leaves a window, or a question, with nothing done.
  close: "M3.5 3.5l9 9M12.5 3.5l-9 9",
  remove: "M2 4h12M6 4V2h4v2M3.5 4l1 10h7l1-10M6.5 7v4M9.5 7v4",
  save: "M2 2h9.5L14 4.5V14H2zM5 2v4h5V2M5 14V9.5h6V14",
  // A saved file goes online: from here on it runs.
  apply: "M4 2.5v11l9-5.5z",
  // Turned off, as a station taken offline.
  power: "M8 1.5V8M4.5 4a5.5 5.5 0 1 0 7 0",
  stop: "M3.5 3.5h9v9h-9z",
  // The switch as it will stand.
  switchOn: "M1.5 4.5h13v7h-13zM9.5 7h2.5v2H9.5z",
  switchOff: "M1.5 4.5h13v7h-13zM4 7h2.5v2H4z",
  review: "M3 1.5h7l3 3v10H3zM5.5 9l2 2 3.5-4",
  // Said yes to, or done.
  tick: "M2.5 8.5l3.5 3.5 7.5-8",
  settings: "M2 5h6M12 5h2M2 11h2M8 11h6M8 3h4v4H8zM4 9h4v4H4z",
  versions: "M3 5.5A6 6 0 1 1 2 9M3 2v3.5h3.5M8 5v3.5l2.5 1.5",
  compare: "M2 5h11M10 2l3 3-3 3M14 11H3M6 8l-3 3 3 3",
  goBack: "M6 3L2.5 6.5 6 10M2.5 6.5H10a3.7 3.7 0 0 1 0 7.5H6",
  // The same thing asked once more: a connection, a check, the page.
  again: "M13 6A5.5 5.5 0 1 0 13.5 9M13.5 2.5V6H10",
  // A plug: whether a database answers.
  test: "M6 1.5V5M10 1.5V5M4 5h8v3a4 4 0 0 1-8 0zM8 12v3",
  addUser: "M6 8a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM1 14c0-3 2-4 5-4s5 1 5 4M13 5v5M10.5 7.5h5",
  addService: "M1.5 4h8v8h-8zM4 6.5L5.5 8 4 9.5M13 5.5v5M10.5 8h5",
  user: "M8 8a3 3 0 1 0 0-6 3 3 0 0 0 0 6zM3 14c0-3 2-4 5-4s5 1 5 4",
  password: "M3 7h10v7H3zM5 7V5a3 3 0 0 1 6 0v2M8 10v1.5",
  unlock: "M3 7h10v7H3zM5 7V5a3 3 0 0 1 5.8-1.2M8 10v1.5",
  key: "M4.5 5.5a2.5 2.5 0 1 0 0 5 2.5 2.5 0 0 0 0-5zM7 8h7.5M11.5 8v3M14.5 8v2.5",
  enter: "M9 2h5v12H9M2 8h8M7 5l3 3-3 3",
  leave: "M7 2H2v12h5M6 8h8M11 5l3 3-3 3",
  next: "M2 8h11M9 4l4 4-4 4",
  trust: "M8 1.5l5.5 2V8c0 3.5-2.5 5.5-5.5 6.5C5 13.5 2.5 11.5 2.5 8V3.5zM5.5 8l2 2 3-4",
  distrust: "M8 1.5l5.5 2V8c0 3.5-2.5 5.5-5.5 6.5C5 13.5 2.5 11.5 2.5 8V3.5zM6 6l4 4M10 6l-4 4",
  search: "M7 2a5 5 0 1 0 0 10A5 5 0 0 0 7 2zM10.5 10.5L14 14",
  filter: "M2 3h12L9.5 8.5V14l-3-2V8.5z",
  noFilter: "M1.5 2.5h10L8 7.5V13l-3-2V7.5zM10.5 9.5l4 4M14.5 9.5l-4 4",
  copy: "M5 5h9v9H5zM2 11V2h9",
  file: "M3.5 1.5h6l3 3v10h-9zM9.5 1.5v3h3",
  download: "M8 2v8M4.5 6.5L8 10l3.5-3.5M2 10.5V14h12v-3.5",
  // Brought back from a file.
  restore: "M8 10V2M4.5 5.5L8 2l3.5 3.5M2 10.5V14h12v-3.5",
  // Back to the very beginning.
  startOver: "M3 3v10M13 3.5L6 8l7 4.5z",
  link: "M6.5 9.5l3-3M7.5 4.5l1.7-1.7a2.8 2.8 0 0 1 4 4L11.5 8.5M8.5 11.5l-1.7 1.7a2.8 2.8 0 0 1-4-4L4.5 7.5",
  // An alias's real name.
  reveal: "M1.5 8C4 3.5 12 3.5 14.5 8 12 12.5 4 12.5 1.5 8zM8 6a2 2 0 1 0 0 4 2 2 0 0 0 0-4z",
};

export type GlyphName = keyof typeof paths;

type Props = { name: GlyphName; className?: string };

// A drawn sign rather than a character: a font's arrows and crosses change
// with the language's face, and these keep the same weight and square ends.
export function Glyph({ name, className = "" }: Props) {
  return (
    <svg viewBox="0 0 16 16" className={`shrink-0 ${className}`} aria-hidden="true">
      <path d={paths[name]} fill="none" stroke="currentColor" strokeWidth="1.5" strokeLinecap="square" />
    </svg>
  );
}
