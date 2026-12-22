// Renames saved from the editor move the address and read the file again,
// in either order, and a second may be saved before the first is read back.
// Key is the transaction the editor was opened on; names, every name it has
// had since, the newest last; reached, the place in names of the newest one
// the address has been on.
export type Renamed = { key: string; names: string[]; reached: number };

// The renames once one more is saved, from the name the address is on.
export function renamedTo(renamed: Renamed | null, transaction: string, next: string): Renamed {
  return renamed === null ? { key: transaction, names: [transaction, next], reached: 0 } : { ...renamed, names: [...renamed.names, next] };
}

// While the address is on one of the names, and not on one older than the
// newest it reached, the transaction is the first name the file holds, in
// this order: the address's, then the others from the newest; and the editor
// keeps its key, so it stays the same one instead of opening empty until the
// file read again arrives. Null otherwise: the person went elsewhere, or back
// to a name that is gone.
export function following(transaction: string, renamed: Renamed | null, holds: (name: string) => boolean): { name: string; key: string } | null {
  const at = renamed === null ? -1 : renamed.names.lastIndexOf(transaction);
  if (renamed === null || at < renamed.reached) {
    return null;
  }
  const name = [transaction, ...[...renamed.names].reverse()].find(holds) ?? transaction;
  return { name, key: renamed.key };
}
