const paths = {
  filled: "M1 1h10v10H1z",
  hollow: "M1.75 1.75h8.5v8.5h-8.5z",
  half: "M1.75 1.75h8.5v8.5h-8.5z",
  diamond: "M6 .5 11.5 6 6 11.5.5 6z",
  warn: "M6 .5 11.5 11.5H.5z",
};

type Props = { shape: keyof typeof paths; className?: string };

// A shape for each state as well as a colour: the page is read beside
// machines, in poor light and on small panels.
export function StatusMark({ shape, className = "" }: Props) {
  const outlined = shape === "hollow" || shape === "half";

  return (
    <svg viewBox="0 0 12 12" className={`h-3 w-3 shrink-0 ${className}`} aria-hidden="true">
      <path d={paths[shape]} fill={outlined ? "none" : "currentColor"} stroke={outlined ? "currentColor" : "none"} strokeWidth="1.5" />
      {shape === "half" && <path d="M1.75 1.75h4.25v8.5H1.75z" fill="currentColor" />}
    </svg>
  );
}
