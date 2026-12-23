import { read, send } from "../access";
import type { Compared } from "../compare";
import { stationPath, type Changed } from "../stations";
import { parseStation, type StationFile } from "../transactions";

// How a version came to run, mirroring VersionOrigin: from is the version it
// was made from when somebody went back to one, null when the station's file
// was applied; approvedBy is who approved that file, null for nobody.
type VersionOrigin = { at: string; by: string | null; reason: string; from: number | null; approvedBy: string | null };

// One version in the list, the newest first, mirroring VersionSummary. Its
// origin is null when its file will not open; online is whether it is the
// one that runs.
export type VersionSummary = { number: number; origin: VersionOrigin | null; online: boolean };

type VersionDifference = { path: string; version: string | null; other: string | null };

type VersionComparison = { online: VersionDifference[] | null; offline: VersionDifference[] | null };

// What a version can be compared with, by the names the server gives them.
export type Beside = "online" | "offline";

// A version set beside what runs and beside the file: the version is what
// would come, so it is the side after. Null for a side there is not. The
// version's own text names the steps.
export type ComparedVersion = Record<Beside, Compared[] | null> & { station: StationFile | null };

const versionPath = (id: string, number: number) => `${stationPath(id)}/versions/${number}`;

export async function listVersions(id: string): Promise<VersionSummary[] | null> {
  return (await read<{ versions: VersionSummary[] }>(`${stationPath(id)}/versions`))?.versions ?? null;
}

export async function compareVersion(id: string, number: number): Promise<ComparedVersion | null> {
  const [compared, version] = await Promise.all([
    read<VersionComparison>(`${versionPath(id, number)}/compare`),
    read<{ text: string }>(versionPath(id, number)),
  ]);
  return compared === null || version === null
    ? null
    : { online: asSides(compared.online), offline: asSides(compared.offline), station: parseStation(version.text) };
}

export function goBackTo(id: string, number: number, reason: string) {
  return send<Changed>(`${versionPath(id, number)}/apply`, { reason });
}

const asSides = (differences: VersionDifference[] | null) => differences?.map(({ path, version, other }) => ({ path, before: other, after: version })) ?? null;
