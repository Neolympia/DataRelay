import type { ReactNode } from "react";
import { protocolFor, type Catalog } from "../catalog";
import { useI18n } from "../i18n";
import type { Key } from "../i18n/en";
import { pieceText } from "../pieceLabel";
import { StatusMark } from "../StatusMark";
import type { DeviceState, FoundDevice } from "./search";

type Props = { known: Catalog; device: FoundDevice; running: boolean; pieceName: (name: string) => string; onChoose: () => void };

// One found device. Those no station can be made for are shown too, with the
// reason, so that a PLC somebody looks for is never simply missing.
export function DeviceTile({ known, device, running, pieceName, onChoose }: Props) {
  const { t } = useI18n();
  const shape = "tile flex min-h-56 flex-col gap-1.5 bg-(--face) p-5 text-left text-text";
  const inside = (
    <>
      <span className="font-display text-device-title font-bold uppercase [overflow-wrap:anywhere]">{device.model ?? t("search.device.unknownModel")}</span>
      {device.orderNumber !== null && <span className="font-mono text-label text-text-muted">{device.orderNumber}</span>}
      <DeviceFacts device={device} />
      <span className="mt-auto flex items-center gap-2 pt-2 font-mono text-label uppercase">
        <StateOf known={known} device={device} running={running} />
      </span>
      <span className="font-mono text-label uppercase text-text-dim [overflow-wrap:anywhere]">{sources()}</span>
    </>
  );

  return device.state === "Ready" ? (
    <button type="button" className={`${shape} cursor-pointer transition-colors`} onClick={onChoose}>
      {inside}
    </button>
  ) : (
    <div className={`${shape} pointer-events-none opacity-60`}>{inside}</div>
  );

  function sources() {
    if (device.neighbourOf !== null) {
      return device.neighbourPort === null
        ? t("search.device.neighbour", { device: device.neighbourOf })
        : t("search.device.neighbourAt", { device: device.neighbourOf, port: device.neighbourPort });
    }
    return [...new Set([...device.probes, ...device.answers.map((answer) => answer.protocol)])].map(pieceName).join(" · ");
  }
}

// What a device says of itself, the same on its tile and once chosen for a new
// station. The address row can be given in place of the one the device told, as
// a field. Every address is shown, the one a station is offered first: devices
// are told apart by what they say of themselves, so a second one may be
// another's.
export function DeviceFacts({ device, address }: { device: FoundDevice; address?: ReactNode }) {
  const { t } = useI18n();
  return (
    <dl className="mt-1 grid grid-cols-[auto_1fr] gap-x-3 gap-y-0.5 font-mono text-label">
      <Fact name={t("search.device.name")} value={device.name} />
      {address ?? (
        <Fact name={t("search.device.address")} value={[device.address, ...device.otherAddresses].filter((each) => each !== null).join(", ") || null} />
      )}
      <Fact name={t("search.device.mac")} value={device.mac} />
      <Fact name={t("search.device.firmware")} value={device.firmware} />
    </dl>
  );
}

function Fact({ name, value }: { name: string; value: string | null }) {
  return (
    <>
      <dt className="uppercase text-text-dim">{name}</dt>
      <dd className="[overflow-wrap:anywhere]">{value ?? "—"}</dd>
    </>
  );
}

const stateTexts: Record<Exclude<DeviceState, "Ready" | "Used">, Key> = {
  NoAddress: "search.device.noAddress",
  OutsideNetworks: "search.device.outside",
  ProtocolOff: "search.device.off",
  Untried: "search.device.untried",
};

function StateOf({ known, device, running }: { known: Catalog; device: FoundDevice; running: boolean }) {
  const { t, tn } = useI18n();
  const protocol = protocolFor(known, device.controller);
  const label = protocol === null ? "" : pieceText(t, protocol.label);
  if (device.state === "Ready") {
    const answer = device.answers.find((each) => each.protocol === protocol?.name) ?? device.answers[0];
    const answering = known.protocols.find((each) => each.name === answer?.protocol);
    return (
      <>
        <StatusMark shape="filled" className="text-acid" />
        {t("search.device.ready", { protocol: answering ? pieceText(t, answering.label) : label, port: String(answer?.port ?? "") })}
      </>
    );
  }
  if (device.state === "Used") {
    return (
      <span className="bg-ground px-2 py-0.5 text-cyan outline-1 -outline-offset-1 outline-cyan">
        {tn("search.device.used", { station: <span translate="no">{device.station ?? ""}</span> })}
      </span>
    );
  }
  const checking = device.state === "Untried" && running;
  return (
    <>
      <StatusMark shape={checking ? "half" : "hollow"} className={checking ? "text-cyan" : "text-text-dim"} />
      {checking ? t("search.device.checking") : t(stateTexts[device.state], { protocol: label })}
    </>
  );
}
