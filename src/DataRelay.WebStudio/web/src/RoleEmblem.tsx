import { overTheInstallation, type Role } from "./roles";

// What each role is for, in one drawing: an eye that sees, a try again, a shield over what
// is trusted, blocks joined, a key to the accounts, a crown, the pages of a log.
const signs: Record<Role, string> = {
  Observer: "M1.5 9S4.5 4 9 4s7.5 5 7.5 5-3 5-7.5 5-7.5-5-7.5-5zM7.5 7.5h3v3h-3z",
  Operator: "M14.5 5.5A6.5 6.5 0 1 0 15.5 10M15.5 2v4h-4",
  Maintainer: "M9 1.5 15 4v5c0 4-3 6.5-6 7.5-3-1-6-3.5-6-7.5V4zM6 9l2.2 2.2L12.2 7",
  Integrator: "M2 3h6v4H2zM10 11h6v4h-6zM5 7v6h5",
  Administrator: "M2 5.5h6v6H2zM8 8.5h8M12.5 8.5V12M15.5 8.5V11",
  Owner: "M2 14.5V5l4 4 3-6 3 6 4-4v9.5z",
  Auditor: "M4 2h8l2.5 2.5V16H4zM6.5 7H12M6.5 10H12M6.5 13h3",
};

// A role's emblem, beside its name wherever the page says it: never alone, since a drawing
// has to be learnt, so a screen reader is spared it. The roles over the installation stand
// on acid; the auditor, apart from the ladder, in a plain outline with no cut corner.
export function RoleEmblem({ of, className = "" }: { of: Role; className?: string }) {
  const plate =
    of === "Auditor"
      ? "border border-line-strong text-text"
      : `[clip-path:polygon(0_0,calc(100%-7px)_0,100%_7px,100%_100%,7px_100%,0_calc(100%-7px))] ${
          overTheInstallation(of) ? "bg-acid text-on-bright" : "bg-plate-raised text-text"
        }`;

  return (
    <span aria-hidden="true" className={`inline-grid size-7 shrink-0 place-items-center ${plate} ${className}`}>
      <svg viewBox="0 0 18 18" className="size-4.5">
        <path d={signs[of]} fill="none" stroke="currentColor" strokeWidth="1.7" />
      </svg>
    </span>
  );
}
