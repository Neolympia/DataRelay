import { FieldName } from "./FieldName";
import { type FieldBase, useFieldPath } from "./fieldPath";
import type { Problem } from "./transactions";
import { useFinding } from "./useFinding";

type Props = { className?: string; heading: string; items: Problem[]; within?: string; base?: FieldBase };

// What validation found in a station, each with the field it is about. Fields
// are named from where the reader already is: inside a transaction, the
// transaction itself is left out. Base is the part of the station file the
// page holds, so steps and transactions are named as the reader sees them.
// With every finding shown elsewhere on the page, the heading stands alone:
// it still says so above a list that may run below the screen.
export function FindingList({ className, heading, items, within, base = { path: "", node: null } }: Props) {
  const explain = useFinding();
  const field = useFieldPath(base);
  return (
    <div className={className}>
      <p>{heading}</p>
      {items.length > 0 && (
        <ul className="mt-1 list-disc space-y-0.5 pl-5 text-label">
          {items.map((item) => (
            <li key={`${item.path}:${item.message}`}>
              <FieldName text={field(item.path, within)} path={item.path} />
              {explain(item)}
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}
