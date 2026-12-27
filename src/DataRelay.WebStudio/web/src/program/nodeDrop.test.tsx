import { createEvent, fireEvent, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { show } from "../testing";
import type { Browsed } from "./browse";
import { dragNode, type Insert, InsertContext, useNodeDrop } from "./nodeDrop";

const item = { node: { name: "Trigger", address: "Load/Trigger" }, name: "Load.Trigger" } as Browsed;
const type = "application/x-datarelay-plc-node";

function Place() {
  return <p {...useNodeDrop(() => "onlyOne")}>Here</p>;
}

// What a drag carries from one element to another; jsdom has none.
function carried(data: Record<string, string> = {}) {
  return {
    getData: (kind: string) => data[kind] ?? "",
    setData: (kind: string, value: string) => {
      data[kind] = value;
    },
  };
}

function fire(kind: "drop" | "dragStart", text: string, dataTransfer: ReturnType<typeof carried>) {
  const event = createEvent[kind](screen.getByText(text));
  Object.defineProperty(event, "dataTransfer", { value: dataTransfer });
  fireEvent(screen.getByText(text), event);
}

describe("useNodeDrop", () => {
  // Rule: only a node whose drag began on this page is inserted, once, and as
  // the page held it; whatever else comes under the same type is left alone.
  // Tried with a node dragged from the tree, dropped twice, and with what
  // another page may write. Risk: another page putting a tag of its choice
  // in the program somebody is editing.
  it("takes only a node dragged from this page", () => {
    const insert = vi.fn<Insert>();
    show(
      <InsertContext.Provider value={insert}>
        <div draggable onDragStart={(event) => dragNode(event, item)}>
          Node
        </div>
        <Place />
      </InsertContext.Provider>,
    );

    fire("drop", "Here", carried({ [type]: JSON.stringify(item) }));
    const mine = carried();
    fire("dragStart", "Node", mine);
    fire("drop", "Here", carried({ [type]: JSON.stringify(item) }));
    expect(insert).not.toHaveBeenCalled();

    fire("drop", "Here", mine);
    fire("drop", "Here", mine);
    expect(insert).toHaveBeenCalledTimes(1);
    expect(insert.mock.calls[0][0]).toBe(item);
  });
});
