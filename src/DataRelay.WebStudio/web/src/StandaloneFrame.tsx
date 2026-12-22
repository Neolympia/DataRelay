import type { ComponentProps, ReactNode } from "react";
import { LanguagePicker } from "./LanguagePicker";
import { StatusMark } from "./StatusMark";
import { Wordmark } from "./Wordmark";

// The frame of the screens shown before anybody is signed in, where the
// studio's top bar has nothing to offer: the wordmark and the language, the
// hazard band while DataRelay as a whole is stopped, then one reading column,
// the same on every screen so that moving from one to the next moves nothing.
//
// Wide holds the sign-in, whose form stands beside the name drawn large.
export function StandaloneFrame({ stopped = false, wide = false, children }: { stopped?: boolean; wide?: boolean; children: ReactNode }) {
  return (
    <div className="min-h-screen bg-ground text-text">
      <header className="flex items-center border-b border-line px-4 sm:px-9">
        <Wordmark as="p" />
        <div className="ml-auto font-mono text-label uppercase text-text-muted">
          <LanguagePicker compact />
        </div>
      </header>
      {stopped && <div className="hazard" aria-hidden="true" />}

      <main className={`mx-auto box-content ${wide ? "max-w-[72rem]" : "max-w-[45rem]"} space-y-10 px-4 py-10 sm:px-9 sm:py-14`}>{children}</main>
    </div>
  );
}

// The screen's title, in the display type.
export function ScreenTitle({ children }: { children: ReactNode }) {
  return <h1 className="text-balance font-display text-display font-extrabold uppercase">{children}</h1>;
}

// Where DataRelay stands, under a screen's title: a mark and a word, read by shape as well as colour.
export function ScreenState({ shape, tone, children }: { shape: ComponentProps<typeof StatusMark>["shape"]; tone: string; children: ReactNode }) {
  return (
    <p className="flex items-center gap-2 font-mono text-label uppercase">
      <StatusMark shape={shape} className={tone} />
      <span className="text-text-muted">{children}</span>
    </p>
  );
}

export const stepHeading = "font-display text-section-title font-bold uppercase text-text";
export const stepText = "max-w-[65ch] text-text-muted";
// What may be typed on these screens is one width, whatever it holds: the column reads as one edge.
export const screenFields = "max-w-md";
// A screen's buttons are as wide as their words, and on a phone as wide as the column.
export const screenAction = "w-full sm:w-auto";

// A path or a folder on a line of its own, in mono, so it can be read and
// copied whole rather than found inside a sentence.
export function Path({ children }: { children: string }) {
  return <p className="border border-line bg-plate px-3 py-2 font-mono text-label text-text [overflow-wrap:anywhere]">{pathParts(children)}</p>;
}

// A path wraps after its separators on a narrow screen, never inside a name it can keep whole;
// the break is no character, so the path copied is the path.
export function pathParts(path: string): ReactNode[] {
  return path.split(/(?<=[\\/])/).flatMap((part, index) => (index === 0 ? [part] : [<wbr key={index} />, part]));
}
