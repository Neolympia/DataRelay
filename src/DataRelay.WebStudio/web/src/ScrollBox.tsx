import { useLayoutEffect, useRef, type ReactNode } from "react";

type Props = {
  // The box's own look, its border included: the line at an edge is that border, lit.
  className: string;
  children: ReactNode;
};

// A box whose content may be taller than it. An edge with more beyond it is a strong line,
// as sharp as every other rule of the page, and goes once that end is reached. The line is
// the box's border, not a background, which a field passing under the edge would break.
export function ScrollBox({ className, children }: Props) {
  const box = useRef<HTMLDivElement>(null);
  const content = useRef<HTMLDivElement>(null);

  // Measured as it scrolls, and as the window or what it holds changes size: a refusal, or
  // a section that opens.
  useLayoutEffect(() => {
    const shown = box.current!;
    const measure = () => {
      shown.toggleAttribute("data-above", shown.scrollTop > 0);
      // Less than a pixel is a rounding, not more to read.
      shown.toggleAttribute("data-below", shown.scrollHeight - shown.clientHeight - shown.scrollTop >= 1);
    };
    measure();
    const watch = new ResizeObserver(measure);
    watch.observe(shown);
    watch.observe(content.current!);
    shown.addEventListener("scroll", measure, { passive: true });
    return () => {
      watch.disconnect();
      shown.removeEventListener("scroll", measure);
    };
  }, []);

  return (
    <div ref={box} className={`overflow-auto data-above:border-t-line-strong data-below:border-b-line-strong ${className}`}>
      <div ref={content}>{children}</div>
    </div>
  );
}
