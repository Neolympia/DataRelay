import { createContext, useContext, useEffect, useMemo, useState } from "react";
import type { ControllerPage } from "../../../../DataRelay.Engine/Pieces/ControllerPage";
import { controllerOf, controllerPage, type PlcTypeInfo, protocolOf, providerOf, useCatalog } from "../catalog";
import type { StationFile } from "../transactions";

// What the editor of a transaction knows of its station's pieces: the types
// of its controller and its script for the page; the most elements of an array its protocol carries, the
// intervals an Overclock reads at, and whether it finds a text's length; the
// label its database provider gives a parameter's type. Null where the
// station names none the server has, or the catalog has not arrived: a type
// is then typed by hand, no tag is linked by name and none imported, an
// array's length and an interval are the server's to check, no length is
// looked for, and a parameter's type is just a type.
export type StationPieces = {
  types: PlcTypeInfo[] | null;
  page: ControllerPage | null;
  mostElements: number | null;
  overclockIntervals: number[] | null;
  findsLength: boolean;
  parameterType: string | null;
};

export const noPieces: StationPieces = { types: null, page: null, mostElements: null, overclockIntervals: null, findsLength: false, parameterType: null };

export const PiecesContext = createContext<StationPieces>(noPieces);

export const usePieces = (): StationPieces => useContext(PiecesContext);

// The pieces the station's file names, by the catalog: what its page gives
// everything under it, the editor, the settings and the findings alike, so a
// field is named the same way wherever it is shown.
export function useStationPieces(file: StationFile | null): StationPieces {
  const known = useCatalog();
  const controller = known ? controllerOf(known, file?.controller) : null;
  const protocol = known ? protocolOf(known, file?.plc) : null;
  const provider = known ? providerOf(known, file?.database) : null;
  const page = useControllerPage(controller?.page ? controller.name : null);
  return useMemo(
    () => ({
      types: controller?.types ?? noPieces.types,
      page,
      mostElements: protocol?.mostArrayElements ?? noPieces.mostElements,
      overclockIntervals: protocol?.overclockIntervals ?? noPieces.overclockIntervals,
      findsLength: protocol?.findsLength ?? noPieces.findsLength,
      parameterType: provider?.parameterType ?? noPieces.parameterType,
    }),
    [controller, page, protocol, provider],
  );
}

// The script of the controller named, once loaded; null before, without a
// name, or when it could not be loaded.
function useControllerPage(name: string | null): ControllerPage | null {
  const [loaded, setLoaded] = useState<{ name: string; page: ControllerPage | null } | null>(null);
  useEffect(() => {
    if (name === null) {
      return;
    }
    let current = true;
    void controllerPage(name).then((page) => {
      if (current) {
        setLoaded({ name, page });
      }
    });
    return () => {
      current = false;
    };
  }, [name]);
  return loaded !== null && loaded.name === name ? loaded.page : null;
}

// Whether the controller declares a type's length with each tag, as with a
// text; a type it does not have takes none.
export const takesLength = (pieces: StationPieces, type: string | undefined): boolean =>
  pieces.types?.some((each) => each.name === type && each.takesLength) ?? false;
