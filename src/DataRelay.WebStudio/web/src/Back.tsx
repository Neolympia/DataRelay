import type { ReactNode } from "react";

// The way back to the page above, named after it.
export function Back({ label, onBack }: { label: ReactNode; onBack: () => void }) {
  return (
    <button
      type="button"
      onClick={onBack}
      className="inline-flex min-h-8 items-center text-small text-text-muted hover:text-text finger:min-h-11 finger:min-w-11"
    >
      {/* One run of text: apart, the space before a name in an element of its own is lost. */}
      <span>‹ {label}</span>
    </button>
  );
}
