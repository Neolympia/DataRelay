import { useState, type FormEvent } from "react";
import type { Refused } from "./access";
import { protocolFor, useCatalog } from "./catalog";
import { useI18n } from "./i18n";
import { pieceText } from "./pieceLabel";
import { ChosenDevice } from "./search/ChosenDevice";
import { answerAt, linkChoices } from "./search/link";
import { LinkChoices } from "./search/LinkChoices";
import { useOffers } from "./search/useOffers";
import { DeviceStep } from "./search/DeviceStep";
import { proposed, type FoundDevice } from "./search/search";
import { useSearch } from "./search/useSearch";
import { stations } from "./stations";
import { Back } from "./Back";
import { FloatingField } from "./SignInFields";
import { Button } from "./Button";
import { choice, iconButton, tab, windowFull, windowTitle } from "./ui";
import { Modal } from "./Modal";
import { useFinding } from "./useFinding";
import { useRefusal } from "./useRefusal";
import { Problem } from "./Problem";

type Props = { onCreated: (id: string) => void; onClose: () => void };

// A new station in two steps: its device, found by the search or not, and
// then the link it makes: the PLC with its address, the protocol that reaches
// it, with the choices of its section such as how the link is protected,
// and the station with its name and the kind of PLC it is, as the catalog's
// controllers; the server completes the address as that protocol does.
// Everything else is set inside the station, which starts as a draft listing
// what it still lacks.
export function NewStationDialog({ onCreated, onClose }: Props) {
  const { t } = useI18n();
  const explainRefusal = useRefusal();
  const explainFinding = useFinding();
  const known = useCatalog();
  const inUse = useSearch();
  const [step, setStep] = useState<"device" | "name">("device");
  // Null when the station is entered by hand.
  const [chosen, setChosen] = useState<FoundDevice | null>(null);
  const [name, setName] = useState("");
  // Null for the catalog's first, until one is picked.
  const [picked, setPicked] = useState<string | null>(null);
  const controller = picked ?? known?.controllers[0]?.name ?? "";
  const protocol = known ? protocolFor(known, controller) : null;
  const address = protocol?.address;
  const [typed, setTyped] = useState("");
  // The protocol's choices a person picked, by their keys; the rest follow
  // what the PLC offers.
  const [linkPicked, setLinkPicked] = useState<Record<string, string>>({});
  const { offers, asking } = useOffers(step === "name" ? protocol : null, typed, protocol ? answerAt(chosen, protocol, typed) : null);
  const link = protocol ? linkChoices(protocol, offers, linkPicked) : [];
  const [refused, setRefused] = useState<Refused | null>(null);
  const [busy, setBusy] = useState(false);

  function fill(device: FoundDevice | null, filled: { name: string; controller: string | null; address: string }) {
    setChosen(device);
    setName(filled.name);
    setPicked(filled.controller);
    setTyped(filled.address);
    setLinkPicked({});
    setRefused(null);
    setStep("name");
  }

  async function create(event: FormEvent) {
    event.preventDefault();
    setBusy(true);
    const fields = Object.fromEntries(link.map((each) => [each.field.key, each.value]));
    const outcome = await stations.create(name, typed, controller, fields);
    setBusy(false);
    if (outcome.ok) {
      onCreated(outcome.data.id);
    } else {
      setRefused(outcome);
    }
  }

  // A station is refused with its errors, each with its code: a name that
  // is missing, or one another station already has, said under the name; a
  // refusal of another kind, such as a studio that does not answer, is
  // translated as usual and said under the form.
  const aboutName = refused?.errors.filter((error) => error.path === "name") ?? [];
  const nameRefusal = aboutName.length > 0 ? aboutName.map(explainFinding).join(" ") : null;
  const explain = (refusal: Refused) => {
    const others = refusal.errors.filter((error) => error.path !== "name");
    return others.length > 0
      ? others.map(explainFinding).join(" ")
      : refusal.errors.length > 0
        ? null
        : refusal.code !== null
          ? explainRefusal(refusal)
          : t("error.unexpected", { message: refusal.message });
  };
  const formRefusal = refused === null ? null : explain(refused);

  return (
    <Modal onClose={onClose} labelledBy="new-station-title" className={`${windowFull} overflow-y-auto border border-line-strong bg-ground p-4 sm:p-6`}>
      <div className="flex items-start justify-between gap-4">
        <h2 id="new-station-title" className={windowTitle}>
          {t("stations.new")}
        </h2>
        <button type="button" aria-label={t("compare.close")} className={iconButton} onClick={onClose}>
          <svg viewBox="0 0 12 12" className="h-3 w-3" aria-hidden="true">
            <path d="M1 1l10 10M11 1 1 11" stroke="currentColor" strokeWidth="2" />
          </svg>
        </button>
      </div>
      <nav className="mt-3 flex overflow-x-auto border-b border-line">
        <button type="button" aria-current={step === "device" ? "step" : undefined} className={tab(step === "device")} onClick={() => setStep("device")}>
          1 · {t("search.step.device")}
        </button>
        <button type="button" aria-current={step === "name" ? "step" : undefined} className={tab(step === "name")} onClick={() => setStep("name")}>
          2 · {t("search.step.name")}
        </button>
      </nav>
      {/* Both steps need the catalog: without it no device can be told apart, and no controller chosen. */}
      {known === null && <Problem className="mt-4">{t("stations.catalogUnavailable")}</Problem>}

      {step === "device" ? (
        <DeviceStep
          known={known}
          inUse={inUse}
          onChoose={(device) => known && fill(device, proposed(known, device))}
          onManual={() => fill(null, { name: "", controller: null, address: "" })}
        />
      ) : (
        <form className="space-y-4 pt-5" onSubmit={(event) => void create(event)}>
          {chosen && <Back label={t("search.chooseAnother")} onBack={() => setStep("device")} />}
          {/* The PLC, the protocol that reaches it and the station: one link, read left to right, top to bottom on a phone. */}
          <div className="grid gap-x-0 gap-y-4 lg:grid-cols-[minmax(0,1fr)_minmax(13rem,17rem)_minmax(0,1fr)] lg:items-center">
            <ChosenDevice
              device={chosen}
              address={
                address
                  ? { label: pieceText(t, address.label), hint: address.hint === null ? null : pieceText(t, address.hint), value: typed, onChange: setTyped }
                  : null
              }
            />
            <div className="relative flex min-h-12 items-center justify-center before:absolute before:inset-y-0 before:left-1/2 before:border-l-2 before:border-dashed before:border-cyan lg:before:inset-x-0 lg:before:inset-y-auto lg:before:top-1/2 lg:before:left-0 lg:before:border-l-0 lg:before:border-t-2">
              {protocol && (
                <LinkChoices
                  protocol={protocol}
                  choices={link}
                  heard={offers !== null}
                  asking={asking}
                  onPick={(key, value) => setLinkPicked({ ...linkPicked, [key]: value })}
                />
              )}
            </div>
            <div className="tile-outline space-y-4 p-5 text-line">
              <FloatingField
                label={t("stations.name")}
                value={name}
                onChange={(e) => setName(e.target.value)}
                autoFocus
                aria-invalid={nameRefusal !== null || undefined}
                aria-describedby={nameRefusal === null ? undefined : "new-station-name-refused"}
              />
              {nameRefusal && <Problem id="new-station-name-refused">{nameRefusal}</Problem>}
              {known && (
                <div role="radiogroup" aria-labelledby="new-station-controller" className="space-y-2">
                  <p id="new-station-controller" className="font-mono text-label uppercase text-text-muted">
                    {t("stations.controller")}
                  </p>
                  <div className="flex flex-wrap">
                    {known.controllers.map((each) => (
                      <label key={each.name} className={choice}>
                        <input
                          type="radio"
                          className="sr-only"
                          name="new-station-controller"
                          checked={controller === each.name}
                          onChange={() => setPicked(each.name)}
                        />
                        {pieceText(t, each.label)}
                      </label>
                    ))}
                  </div>
                </div>
              )}
            </div>
            <div className="space-y-4 lg:col-start-3">
              {formRefusal && <Problem>{formRefusal}</Problem>}
              <Button type="submit" look="primary" sign="add" className="min-h-12 w-full" disabled={busy || name.trim() === "" || controller === ""}>
                {t("stations.create")}
              </Button>
            </div>
          </div>
        </form>
      )}
    </Modal>
  );
}
