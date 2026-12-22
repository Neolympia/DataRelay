import { useI18n } from "../i18n";
import { DatabaseStatus } from "./DatabaseStatus";
import { lookOf, type Database, type Standing } from "./databases";

type Props = { database: Database; standing: Standing | undefined; onOpen: () => void };

// One database of the column: its name, how it stands, where it is and who uses it. Its
// name is the button, stretched over the row, that opens the window where it is checked
// and changed.
export function DatabaseRow({ database, standing, onOpen }: Props) {
  const { t, tn } = useI18n();
  const parts = database.connection?.parts;

  return (
    <li className="relative space-y-1 border-b border-line py-3 transition-colors hover:bg-plate xl:px-3">
      <button
        type="button"
        onClick={onOpen}
        translate="no"
        className="min-h-8 text-left font-mono text-row font-semibold text-text [overflow-wrap:anywhere] after:absolute after:inset-0 after:content-[''] finger:min-h-11"
      >
        {database.name}
      </button>
      <div>
        <DatabaseStatus look={lookOf(database, standing)} />
      </div>
      {parts && (
        <p translate="no" className="font-mono text-label text-text-muted [overflow-wrap:anywhere]">
          {parts.database === null ? parts.server : `${parts.server} / ${parts.database}`}
        </p>
      )}
      <p className="text-small text-text-muted">
        {database.stations.length === 0
          ? t("databases.usedByNone")
          : tn("databases.usedBy", { stations: <span translate="no">{database.stations.join(", ")}</span> })}
      </p>
    </li>
  );
}
