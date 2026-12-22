// A drawn square with its sign beside what opens under its row, so the row reads as one
// that opens, also where no pointer hovers.
export function OpenSign({ open }: { open: boolean }) {
  return (
    <span aria-hidden="true" className="grid size-5 shrink-0 place-items-center border border-line-strong font-mono text-label text-text-muted">
      {open ? "−" : "+"}
    </span>
  );
}
