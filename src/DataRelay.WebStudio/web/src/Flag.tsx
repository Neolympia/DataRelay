import { useId, type ReactNode } from "react";
import type { Language } from "./i18n";

// A flag beside each language, in the 3:2 shape most flags share, square
// as everything else. Drawn here rather than taken from the flag emoji, which
// Windows shows as two letters instead of a flag. A flag of another shape -
// the United Kingdom's is 2:1 - fills the frame and loses a little at the
// sides. A language is not a country: English shows the United Kingdom's
// flag and Chinese that of China, whose script the translation uses.
export function Flag({ language, height = 16 }: { language: Language; height?: number }) {
  const clip = useId();
  const width = height * 1.5;

  return (
    <span aria-hidden="true" className="inline-block shrink-0 overflow-hidden rounded-md ring-1 ring-line" style={{ width, height }}>
      <svg viewBox={frames[language]} preserveAspectRatio="xMidYMid slice" width={width} height={height}>
        {drawings[language](clip)}
      </svg>
    </span>
  );
}

const frames: Record<Language, string> = {
  de: "0 0 5 3",
  en: "0 0 60 30",
  es: "0 0 750 500",
  it: "0 0 3 2",
  ja: "0 0 3 2",
  zh: "0 0 30 20",
};

const drawings: Record<Language, (clip: string) => ReactNode> = {
  de: () => (
    <>
      <rect width="5" height="1" fill="#000000" />
      <rect y="1" width="5" height="1" fill="#DD0000" />
      <rect y="2" width="5" height="1" fill="#FFCE00" />
    </>
  ),
  en: (clip) => (
    <>
      <clipPath id={clip}>
        <path d="M30,15 h30 v15 z v15 h-30 z h-30 v-15 z v-15 h30 z" />
      </clipPath>
      <rect width="60" height="30" fill="#012169" />
      <path d="M0,0 L60,30 M60,0 L0,30" stroke="#FFFFFF" strokeWidth="6" />
      <path d="M0,0 L60,30 M60,0 L0,30" clipPath={`url(#${clip})`} stroke="#C8102E" strokeWidth="4" />
      <path d="M30,0 v30 M0,15 h60" stroke="#FFFFFF" strokeWidth="10" />
      <path d="M30,0 v30 M0,15 h60" stroke="#C8102E" strokeWidth="6" />
    </>
  ),
  es: () => (
    <>
      <rect width="750" height="500" fill="#AA151B" />
      <rect y="125" width="750" height="250" fill="#F1BF00" />
    </>
  ),
  it: () => (
    <>
      <rect width="1" height="2" fill="#009246" />
      <rect x="1" width="1" height="2" fill="#FFFFFF" />
      <rect x="2" width="1" height="2" fill="#CE2B37" />
    </>
  ),
  ja: () => (
    <>
      <rect width="3" height="2" fill="#FFFFFF" />
      <circle cx="1.5" cy="1" r="0.6" fill="#BC002D" />
    </>
  ),
  zh: () => (
    <>
      <rect width="30" height="20" fill="#EE1C25" />
      <polygon points={star(5, 5, 3)} fill="#FFFF00" />
      <polygon points={star(10, 2, 1)} fill="#FFFF00" />
      <polygon points={star(12, 4, 1)} fill="#FFFF00" />
      <polygon points={star(12, 7, 1)} fill="#FFFF00" />
      <polygon points={star(10, 9, 1)} fill="#FFFF00" />
    </>
  ),
};

// A five-pointed star, point up.
function star(cx: number, cy: number, r: number): string {
  return Array.from({ length: 10 }, (_, index) => {
    const radius = index % 2 === 0 ? r : r * 0.382;
    const angle = -Math.PI / 2 + (index * Math.PI) / 5;
    return `${(cx + radius * Math.cos(angle)).toFixed(3)},${(cy + radius * Math.sin(angle)).toFixed(3)}`;
  }).join(" ");
}
