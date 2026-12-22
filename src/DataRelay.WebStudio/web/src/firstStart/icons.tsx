import type { ReactNode } from "react";

// Line-drawn signs, as the transaction editor's steps are: square ends and
// sharp corners, in the colour of the text around them.
function Sign({ children }: { children: ReactNode }) {
  return (
    <svg
      viewBox="0 0 40 40"
      className="h-10 w-10"
      fill="none"
      stroke="currentColor"
      strokeWidth="2"
      strokeLinecap="square"
      strokeLinejoin="miter"
      aria-hidden="true"
    >
      {children}
    </svg>
  );
}

// An empty plate with a place for what comes.
export function NewInstallationSign() {
  return (
    <Sign>
      <path d="M6 6h28v28H6z" />
      <path d="M20 13v14M13 20h14" />
    </Sign>
  );
}

// An arrow turning back onto what was kept.
export function RestoreSign() {
  return (
    <Sign>
      <path d="M9 20a11 11 0 1 0 3.2-7.8" />
      <path d="M12 6v6.5h6.5" />
      <path d="M17 17h6v6h-6z" />
    </Sign>
  );
}

// The data folder as one file.
export function SnapshotSign() {
  return (
    <Sign>
      <path d="M10 6h15l7 7v21H10z" />
      <path d="M25 6v7h7" />
      <path d="M15 20h12M15 25h12M15 30h8" />
    </Sign>
  );
}

// The data key alone.
export function KeySign() {
  return (
    <Sign>
      <path d="M7 14h12v12H7z" />
      <path d="M19 20h15M29 20v6M34 20v4" />
    </Sign>
  );
}
