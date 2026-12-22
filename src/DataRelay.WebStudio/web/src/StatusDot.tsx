import { useI18n } from "./i18n";
import type { Key } from "./i18n/en";
import type { TileState } from "./stations";
import { StatusMark } from "./StatusMark";

const colours: Record<TileState, string> = {
  Connected: "text-acid",
  Connecting: "text-cyan",
  Waiting: "text-hot",
  CredentialUnusable: "text-hot",
  NotApplied: "text-text-dim",
};

const texts: Record<TileState, Key> = {
  Connected: "status.Connected",
  Connecting: "status.Connecting",
  Waiting: "status.Waiting",
  CredentialUnusable: "status.CredentialUnusable",
  NotApplied: "status.NotApplied",
};

const shapes = {
  Connected: "filled",
  Connecting: "half",
  Waiting: "diamond",
  CredentialUnusable: "warn",
  NotApplied: "hollow",
} as const;

type Props = { status: TileState; onHot?: boolean };

export function StatusDot({ status, onHot = false }: Props) {
  const { t } = useI18n();

  return (
    <span className="inline-flex shrink-0 items-center gap-2 font-mono text-label uppercase">
      <StatusMark shape={shapes[status]} className={onHot ? "" : colours[status]} />
      <span className={(status === "Connected" || status === "NotApplied") && !onHot ? "text-text-muted" : ""}>{t(texts[status])}</span>
    </span>
  );
}
