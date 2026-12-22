const paths = {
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
  remove: "M3.5 3.5l9 9M12.5 3.5l-9 9",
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
