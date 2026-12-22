import type { ProtocolInfo, SectionFieldInfo } from "../catalog";
import type { FoundDevice, SearchAnswer } from "./search";

// What the server of a new station's PLC offers for the protocol's fields:
// unknown (null) until it answers, and while it does not.
export type Offers = Record<string, string[]> | null;

// One field of the protocol's section with choices, as the new station
// offers it: the choices the PLC offers, all of them when it did not tell
// or offers none (noneOffered), and the one set.
export type LinkChoice = { field: SectionFieldInfo; options: string[]; value: string; noneOffered: boolean };

// A field's value is the one a person picked while the PLC still offers it;
// otherwise the first the PLC offers, the strongest as the protocol lists its
// choices strongest first; otherwise what the protocol advises.
export function linkChoices(protocol: ProtocolInfo, offers: Offers, picked: Record<string, string>): LinkChoice[] {
  return protocol.fields
    .filter((field) => field.choices.length > 0)
    .map((field) => {
      const offered = offers?.[field.key]?.filter((each) => field.choices.includes(each));
      const options = offered && offered.length > 0 ? offered : field.choices;
      const advised = protocol.advised[field.key];
      const value = [picked[field.key], offered?.[0], advised, field.choices[0]].find((each) => each !== undefined && each !== null && options.includes(each));
      return { field, options, value: value ?? options[0], noneOffered: offered !== undefined && offered.length === 0 };
    });
}

// The answer the search had at the address the station is made for, when
// it had one; the address is typed as the search proposed it.
export function answerAt(device: FoundDevice | null, protocol: ProtocolInfo, typed: string): SearchAnswer | null {
  return device?.answers.find((each) => each.protocol === protocol.name && `${each.address}:${each.port}` === typed.trim()) ?? null;
}
