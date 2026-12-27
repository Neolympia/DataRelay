import { screen } from "@testing-library/react";
import { expect, test } from "vitest";
import { show } from "../testing";
import { DeviceFacts } from "./DeviceTile";
import type { FoundDevice } from "./search";

// A device seen at several addresses shows them all, the one a station is
// offered first, and one with none a dash. Risk: what a device says of itself
// can make it one with another's PLC, and with one address shown nobody would
// see that a second machine is behind the tile.
test("a device shows every address it was seen at", () => {
  const device = { address: "10.0.0.5", otherAddresses: ["10.0.0.2"], mac: "m", name: "n", firmware: "f" } as unknown as FoundDevice;
  show(<DeviceFacts device={device} />);
  expect(screen.getByText("10.0.0.5, 10.0.0.2")).toBeDefined();
  show(<DeviceFacts device={{ ...device, address: null, otherAddresses: [] }} />);
  expect(screen.getByText("—")).toBeDefined();
});
