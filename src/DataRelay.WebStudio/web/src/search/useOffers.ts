import { useEffect, useState } from "react";
import type { ProtocolInfo } from "../catalog";
import type { Offers } from "./link";
import { searches, type SearchAnswer } from "./search";

// How long the address must stay as typed before the PLC is asked: one ask
// per address, not per key.
const settle = 600;

// What the PLC at the address offers: what the search already heard there,
// or else what it answers when asked, once the address is left alone.
// Asking is true while an ask is on its way; an answer for an address since
// changed is dropped.
export function useOffers(protocol: ProtocolInfo | null, typed: string, heard: SearchAnswer | null): { offers: Offers; asking: boolean } {
  const address = typed.trim();
  const ask = heard === null && protocol !== null && address !== "";
  const key = ask ? `${protocol.name} ${address}` : null;
  const [answered, setAnswered] = useState<{ key: string; offers: Offers } | null>(null);

  useEffect(() => {
    if (key === null || protocol === null) {
      return;
    }
    let current = true;
    const timer = setTimeout(() => {
      void searches.knock(protocol.name, address).then((outcome) => {
        if (current) {
          setAnswered({ key, offers: outcome.ok ? (outcome.data.answer?.offered ?? null) : null });
        }
      });
    }, settle);
    return () => {
      current = false;
      clearTimeout(timer);
    };
  }, [key, protocol, address]);

  if (heard !== null) {
    return { offers: heard.offered, asking: false };
  }
  const known = answered !== null && answered.key === key;
  return { offers: known ? answered.offers : null, asking: key !== null && !known };
}
