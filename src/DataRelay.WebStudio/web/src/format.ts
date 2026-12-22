// Numbers with their unit written the way each language writes them - "4
// min", "4 Min.", "4分" - which the browser already knows how to do.
function unit(language: string, value: number, name: string, digits = 0): string {
  return new Intl.NumberFormat(language, {
    style: "unit",
    unit: name,
    unitDisplay: "short",
    maximumFractionDigits: digits,
  }).format(value);
}

// Durations an operator reads at a glance: seconds up to a minute, then
// minutes, then hours, then days, never a decimal they have to parse.
export function since(instant: string, language: string): string {
  const seconds = Math.max(0, Math.round((Date.now() - Date.parse(instant)) / 1000));

  if (seconds < 60) {
    return unit(language, seconds, "second");
  }

  if (seconds < 3600) {
    return unit(language, Math.floor(seconds / 60), "minute");
  }

  const hours = Math.floor(seconds / 3600);
  return hours < 48 ? unit(language, hours, "hour") : unit(language, Math.floor(hours / 24), "day");
}

export function duration(milliseconds: number | null, language: string): string {
  if (milliseconds === null) {
    return "—";
  }

  return milliseconds < 1000 ? unit(language, Math.round(milliseconds), "millisecond") : unit(language, milliseconds / 1000, "second", 1);
}

// A wait counting down, in the words of the language: "14 min 5 s", "1 h 2
// min 5 s", "14分 5秒". Hours appear only once there is an hour to show.
export function countdown(milliseconds: number, language: string): string {
  const total = Math.max(0, Math.ceil(milliseconds / 1000));
  const hours = Math.floor(total / 3600);
  const minutes = Math.floor((total % 3600) / 60);
  const seconds = total % 60;

  return [
    hours > 0 ? unit(language, hours, "hour") : null,
    hours > 0 || minutes > 0 ? unit(language, minutes, "minute") : null,
    unit(language, seconds, "second"),
  ]
    .filter((part) => part !== null)
    .join(" ");
}

export function clock(instant: string | null, language: string): string {
  return instant === null ? "—" : new Date(instant).toLocaleTimeString(language);
}

// Names joined the way each language joins a list - "A, B, and C", "A, B e
// C" - which the browser already knows how to do.
export function list(items: string[], language: string): string {
  return new Intl.ListFormat(language, { type: "conjunction" }).format(items);
}
