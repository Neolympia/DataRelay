import { useI18n } from "./i18n";
import { StatusMark } from "./StatusMark";

// Always last in its grid, and all there is in one with nothing yet: the
// skeleton of a tile of that grid, its size, cuts and name's type, outlined
// where the others are plates, its facts dark bars and its state an empty
// square, so it reads as one still to be filled in; the acid plus before its
// name says who fills it.
const titles = { station: "text-tile-title", device: "text-device-title" } as const;

type Props = { label: string; among: keyof typeof titles; onAdd: () => void };

export function AddTile({ label, among, onAdd }: Props) {
  const { t } = useI18n();
  return (
    <button
      type="button"
      onClick={onAdd}
      className="tile-outline group flex min-h-44 flex-col gap-2 p-5 text-left text-text-muted transition-colors hover:text-text sm:min-h-56"
    >
      <span className={`flex items-baseline gap-2.5 font-display ${titles[among]} font-bold uppercase`}>
        <span className="font-mono text-acid" aria-hidden="true">
          +
        </span>
        {label}
      </span>
      <span className="h-2 w-[70%] bg-plate group-hover:bg-plate-raised" aria-hidden="true" />
      <span className="h-2 w-[45%] bg-plate group-hover:bg-plate-raised" aria-hidden="true" />
      <span className="h-2 w-full bg-plate group-hover:bg-plate-raised" aria-hidden="true" />
      <span className="mt-auto flex items-center gap-2 pt-2 font-mono text-label uppercase text-text-dim" aria-hidden="true">
        <StatusMark shape="hollow" />
        {t("add.toFill")}
      </span>
    </button>
  );
}
