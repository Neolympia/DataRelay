import { screen } from "@testing-library/react";
import { describe, expect, it } from "vitest";
import { AccountView } from "./AccountView";
import { show } from "./testing";

describe("AccountView", () => {
  // Everybody's own page tells DataRelay's version as the studio gave it, the
  // commit included. Risk: a defect reported, or an installation checked
  // against a security advisory, without knowing which DataRelay it is.
  it("tells DataRelay's version as the studio gave it", () => {
    show(<AccountView name="Elena" held={{ role: "Observer", grants: [] }} version="1.2.3+abc" onLanguage={() => {}} onStill={() => {}} />);

    expect(screen.getByRole("region", { name: "DataRelay version" }).textContent).toContain("1.2.3+abc");
  });
});
