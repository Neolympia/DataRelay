// Undefined for an empty field, null for one that is not a whole number the
// file can hold: the server reads these as 32-bit integers. Blanks around it
// and a sign are allowed; an exponent, a hexadecimal or a fraction is not.
export function wholeNumber(value: string): number | undefined | null {
  const trimmed = value.trim();
  if (trimmed === "") {
    return undefined;
  }
  const number = Number(trimmed);
  return /^[-+]?\d+$/.test(trimmed) && Math.abs(number) <= 2 ** 31 - 1 ? number : null;
}
