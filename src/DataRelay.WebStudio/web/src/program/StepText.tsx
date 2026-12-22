import { Fragment, type ReactNode } from "react";
import { useI18n } from "../i18n";
import type { StepSummary } from "./outline";

// What a step's line says of it, closed.
export function StepText({ summary }: { summary: StepSummary }) {
  const { t } = useI18n();
  switch (summary.kind) {
    case "read":
    case "readAll":
    case "write":
    case "writeAll":
      return (
        <Parts
          parts={[
            summary.name ?? (summary.tags === 1 ? summary.first : null),
            summary.tags === 1 && summary.name === null ? null : <Count>{t("prog.list.tags", { count: summary.tags })}</Count>,
            "packet" in summary && summary.packet !== null ? t("prog.list.fromPacket", { packet: summary.packet }) : null,
          ]}
        />
      );
    case "execute":
      return (
        <Parts
          parts={[
            summary.procedure ?? "?",
            <Count>{t("prog.list.inputs", { count: summary.inputs })}</Count>,
            <Count>{t("prog.list.outputs", { count: summary.outputs })}</Count>,
          ]}
        />
      );
    case "set":
      return <>{`${summary.variable ?? "?"} ← ${summary.from ?? summary.value ?? "?"}`}</>;
    case "unknown":
      return <Missing>{t("prog.list.unknown")}</Missing>;
  }
}

// The facts of a line between dots; a name may wrap, a count may not.
export function Parts({ parts }: { parts: ReactNode[] }) {
  return (
    <>
      {parts
        .filter((part) => part !== null)
        .map((part, index) => (
          // The parts are fixed in number and order for a line: their place is their identity.
          <Fragment key={index}>
            {index > 0 && " · "}
            {part}
          </Fragment>
        ))}
    </>
  );
}

// A number never stands on one line and its word on the next, in any language.
export function Count({ children }: { children: string }) {
  return <span className="whitespace-nowrap">{children}</span>;
}

// What a line lacks, said in words rather than left blank.
export function Missing({ children }: { children: ReactNode }) {
  return <span className="font-sans text-small text-text-dim">{children}</span>;
}
