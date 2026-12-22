import { expect, test } from "vitest";
import type { ProtocolInfo } from "../catalog";
import { answerAt, linkChoices } from "./link";
import type { FoundDevice } from "./search";

const protocol = {
  name: "wire",
  advised: { guard: "Middle" },
  fields: [
    { key: "guard", choices: ["Strong", "Middle", "Weak"], protection: null },
    { key: "typed", choices: [], protection: null },
  ],
} as unknown as ProtocolInfo;

const values = (offers: Record<string, string[]> | null, picked: Record<string, string> = {}) =>
  linkChoices(protocol, offers, picked).map(({ field, options, value, noneOffered }) => ({ key: field.key, options, value, noneOffered }));

// A field with choices offers those the PLC offers, in the protocol's order,
// strongest first, and sets the strongest of them; one the person picked
// stays while the PLC offers it; a PLC not heard leaves every choice and the
// protocol's advice; a PLC that offers none of them leaves every choice and
// says so; a typed field is no choice. Risk: a station made with a choice
// its PLC refuses, a weaker one set where a stronger is offered, or a
// person's pick lost to the PLC's answer.
test("the link's choices follow what the PLC offers", () => {
  expect(values({ guard: ["Middle", "Weak", "Unknown"] })).toEqual([{ key: "guard", options: ["Middle", "Weak"], value: "Middle", noneOffered: false }]);
  expect(values({ guard: ["Middle", "Weak"] }, { guard: "Weak" })[0].value).toBe("Weak");
  expect(values({ guard: ["Middle"] }, { guard: "Strong" })[0].value).toBe("Middle");
  expect(values(null)).toEqual([{ key: "guard", options: ["Strong", "Middle", "Weak"], value: "Middle", noneOffered: false }]);
  expect(values({}, { guard: "Strong" })[0].value).toBe("Strong");
  expect(values({ guard: [] })).toEqual([{ key: "guard", options: ["Strong", "Middle", "Weak"], value: "Middle", noneOffered: true }]);
});

// What the search heard is used only at the address and port it heard it
// on, through the station's protocol. Risk: the offers of one server shown
// for an address the person changed, or for another protocol's.
test("the search's answer counts only where it was heard", () => {
  const device = { answers: [{ protocol: "wire", address: "10.0.0.2", port: 4841, offered: {} }] } as unknown as FoundDevice;
  expect(answerAt(device, protocol, " 10.0.0.2:4841 ")).not.toBeNull();
  expect(answerAt(device, protocol, "10.0.0.3:4841")).toBeNull();
  expect(answerAt(device, { ...protocol, name: "other" }, "10.0.0.2:4841")).toBeNull();
  expect(answerAt(null, protocol, "10.0.0.2:4841")).toBeNull();
});
