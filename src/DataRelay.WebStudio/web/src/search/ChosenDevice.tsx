import { useId } from "react";
import { useI18n } from "../i18n";
import { StatusMark } from "../StatusMark";
import { DeviceFacts } from "./DeviceTile";
import type { FoundDevice } from "./search";

type Address = { label: string; hint: string | null; value: string; onChange: (value: string) => void };

type Props = { device: FoundDevice | null; address: Address | null };

// The PLC a new station is made for, at the start of its link: the device as it was
// found, or the skeleton of one entered by hand. Its address is the one fact written
// here, in the row of the address the device told, so that the page shows one address
// and not the found one beside another: what was found fills it, and it can be changed.
export function ChosenDevice({ device, address }: Props) {
  const { t } = useI18n();
  const id = useId();
  const row = address && (
    <>
      <dt className="uppercase text-text-dim">
        <label htmlFor={id}>{address.label}</label>
      </dt>
      <dd>
        <input
          id={id}
          className="w-full border-b border-acid bg-transparent font-mono text-label text-text outline-hidden focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-acid"
          value={address.value}
          onChange={(event) => address.onChange(event.target.value)}
          placeholder="10.0.5.12"
          spellCheck={false}
          aria-describedby={address.hint === null ? undefined : `${id}-hint`}
        />
      </dd>
    </>
  );

  return (
    <div className="space-y-2">
      {device ? (
        <section className="tile tile-head min-h-56 bg-(--face) p-5" aria-label={t("search.chosen")}>
          <p className="font-display text-device-title font-bold uppercase [overflow-wrap:anywhere]">{device.model ?? t("search.device.unknownModel")}</p>
          {device.orderNumber !== null && <p className="font-mono text-label text-text-muted">{device.orderNumber}</p>}
          <DeviceFacts device={device} address={row} />
        </section>
      ) : (
        // A device's skeleton, as tall as a found one: the address is the one fact known, the
        // others dark bars, and its state says it was entered by hand.
        <section className="tile-outline flex min-h-56 flex-col gap-2 p-5 text-line" aria-label={t("search.manual")}>
          <p className="font-display text-device-title font-bold uppercase text-text-muted">{t("search.manual")}</p>
          <dl className="grid grid-cols-[auto_1fr] gap-x-3 gap-y-0.5 font-mono text-label text-text">{row}</dl>
          <span className="mt-1 h-2 w-[70%] bg-plate" aria-hidden="true" />
          <span className="h-2 w-[45%] bg-plate" aria-hidden="true" />
          <span className="h-2 w-full bg-plate" aria-hidden="true" />
          <p className="mt-auto flex items-center gap-2 pt-2 font-mono text-label uppercase text-text-dim">
            <StatusMark shape="hollow" />
            {t("search.byHand")}
          </p>
        </section>
      )}
      {address?.hint && (
        <p id={`${id}-hint`} className="text-label text-text-dim">
          {address.hint}
        </p>
      )}
    </div>
  );
}
