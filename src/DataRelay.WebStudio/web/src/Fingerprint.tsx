import { Fragment } from "react";
import { fingerprintGroups } from "./certificates";

// A fingerprint as tools print it, byte pairs joined by colons, with a wider space after
// every fourth byte so the eye keeps its place against the PLC's panel: the colon there
// stands dimmed between two equal spaces, a seam rather than a label's colon. The space is a
// margin, never a character: what is copied is the plain colon form the PLC's tools show,
// and a line breaks only between groups, never inside one.
export function Fingerprint({ hex }: { hex: string }) {
  const groups = fingerprintGroups(hex);

  return (
    <span className="font-mono text-small tabular-nums text-text">
      {groups.map((group, index) => (
        <Fragment key={index}>
          <span className="whitespace-nowrap">
            {group}
            {index < groups.length - 1 && <span className="mx-1 text-text-dim">:</span>}
          </span>
          {index < groups.length - 1 && <wbr />}
        </Fragment>
      ))}
    </span>
  );
}
