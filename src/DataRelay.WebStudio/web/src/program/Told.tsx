import type { ReactNode } from "react";
import { StatusMark } from "../StatusMark";

const tones = {
  done: { shape: "filled", colour: "text-acid" },
  partial: { shape: "hollow", colour: "text-warn" },
  failed: { shape: "diamond", colour: "text-hot" },
} as const;

// One thing the PLC panel has to say, opened by its mark as a step's findings are.
export function Told({ tone, role, children }: { tone: keyof typeof tones; role?: "status"; children: ReactNode }) {
  const { shape, colour } = tones[tone];
  return (
    <p role={role} className={`flex items-start gap-2 text-label ${colour}`}>
      <StatusMark shape={shape} className="mt-0.5" />
      <span className="min-w-0 break-words">{children}</span>
    </p>
  );
}
