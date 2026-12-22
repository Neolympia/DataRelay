import { isKey, useI18n, type Translate } from "./i18n";
import { pieceText } from "./pieceLabel";
import type { Key } from "./i18n/en";
import type { Problem } from "./transactions";

// The families of values (ValueFamily), each as the reader's word for it.
const familyTexts = {
  Logical: "config.family.Logical",
  WholeNumber: "config.family.WholeNumber",
  RealNumber: "config.family.RealNumber",
  Text: "config.family.Text",
  Binary: "config.family.Binary",
  Moment: "config.family.Moment",
  TimeOfDay: "config.family.TimeOfDay",
  Duration: "config.family.Duration",
  MomentWithOffset: "config.family.MomentWithOffset",
} as const satisfies Record<string, Key>;

type Family = keyof typeof familyTexts;

function isFamily(value: string): value is Family {
  return Object.hasOwn(familyTexts, value);
}

// The values that name a protocol or a database provider, by its label.
const pieceValues = ["protocol", "provider", "kept"] as const;

// A finding the page knows is shown in the reader's language; one whose code
// it does not know is shown as the server said it, so nothing is swallowed.
// A family of values arrives by name and is itself a word to translate, as
// is a piece's label.
export function explainFinding(t: Translate, finding: Problem): string {
  if (!isKey(finding.code)) {
    return finding.message;
  }

  const values = { ...finding.values };
  if (typeof values.family === "string" && isFamily(values.family)) {
    values.family = t(familyTexts[values.family]);
  }
  for (const name of pieceValues) {
    const label = values[name];
    if (typeof label === "string") {
      values[name] = pieceText(t, label);
    }
  }
  return t(finding.code, values);
}

export function useFinding(): (finding: Problem) => string {
  const { t } = useI18n();
  return (finding) => explainFinding(t, finding);
}
