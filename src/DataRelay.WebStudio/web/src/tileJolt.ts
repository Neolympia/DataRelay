import { useEffect, type RefObject } from "react";

// The jolt of a station's tile while the station needs somebody: now and
// then, for under half a second, its text is garbled, split into the cyan and
// amber channels and torn into blocks that jump aside, then it stands as it
// was. The gap is drawn afresh each time, so tiles lit together drift apart
// and none beats like a clock. Two frames of the same tile never differ by a
// flash: no field changes colour as a whole, well within three flashes a
// second.
export const joltGap = { least: 4000, most: 8000 };
const frames = 8;
const frameMs = 55;
const torn = 5;
const garbling = "▓▒░█▚▞";
const blockFaces = ["var(--color-cyan)", "var(--color-acid)", "var(--color-on-bright)"];

const between = (least: number, most: number) => least + Math.random() * (most - least);
const pick = <T>(of: readonly T[]) => of[Math.floor(Math.random() * of.length)];

// The jolt is drawn on copies of the tile laid over it, hidden from screen
// readers, out of reach of the pointer and the keyboard, and without ids: the
// tile itself, what is read and clicked, never changes.
// Each copy is taken from the tile as it stood before the frame, never from
// one that already holds the frame's copies, which would copy them again.
function copyOf(tile: HTMLElement, face: HTMLElement): HTMLElement {
  const copy = face.cloneNode(true) as HTMLElement;
  copy.classList.add("tile-jolt");
  copy.setAttribute("aria-hidden", "true");
  copy.inert = true;
  copy.style.transform = "";
  for (const each of [copy, ...copy.querySelectorAll("[id]")]) {
    each.removeAttribute("id");
  }
  tile.append(copy);
  return copy;
}

function garble(copy: HTMLElement) {
  copy.querySelectorAll("[data-garbled]").forEach((part) => {
    part.textContent = [...(part.textContent ?? "")].map((each) => (each !== " " && Math.random() < 0.2 ? pick([...garbling]) : each)).join("");
  });
}

function frame(tile: HTMLElement, index: number) {
  const face = tile.cloneNode(true) as HTMLElement;
  garble(copyOf(tile, face));
  const split = index < torn ? between(4, 10) : between(1, 3);
  for (const [colour, side] of [
    ["var(--color-cyan)", -1],
    ["var(--color-warn)", 1],
  ] as const) {
    const channel = copyOf(tile, face);
    channel.classList.add("tile-jolt-channel");
    channel.style.color = colour;
    channel.style.transform = `translate(${side * split}px, ${between(-1, 1)}px)`;
  }
  if (index < torn) {
    for (let block = 0; block < 3; block++) {
      const piece = copyOf(tile, face);
      const [x, y, width, height] = [between(0, 75), between(0, 80), between(8, 30), between(6, 22)];
      piece.style.clipPath = `polygon(${x}% ${y}%, ${x + width}% ${y}%, ${x + width}% ${y + height}%, ${x}% ${y + height}%)`;
      piece.style.transform = `translate(${between(-24, 24)}px, ${between(-6, 6)}px)`;
      if (Math.random() < 0.3) {
        piece.style.background = pick(blockFaces);
      }
    }
  }
  tile.style.transform = `translateX(${between(-3, 3)}px)`;
}

function settle(tile: HTMLElement) {
  tile.querySelectorAll(":scope > .tile-jolt").forEach((copy) => copy.remove());
  tile.style.transform = "";
}

// Jolts the tile while on is true; off, or gone, it stands as it was.
export function useTileJolt(tile: RefObject<HTMLElement | null>, on: boolean) {
  useEffect(() => {
    const element = tile.current;
    if (!on || element === null) {
      return;
    }
    let wait = 0;
    let beat = 0;
    const next = () => {
      wait = window.setTimeout(
        () => {
          let index = 0;
          beat = window.setInterval(() => {
            settle(element);
            if (index === frames) {
              window.clearInterval(beat);
              next();
              return;
            }
            frame(element, index++);
          }, frameMs);
        },
        between(joltGap.least, joltGap.most),
      );
    };
    next();
    return () => {
      window.clearTimeout(wait);
      window.clearInterval(beat);
      settle(element);
    };
  }, [tile, on]);
}
