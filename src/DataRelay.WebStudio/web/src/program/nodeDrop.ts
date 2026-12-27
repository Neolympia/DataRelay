import { createContext, type DragEvent, useContext, useEffect, useRef } from "react";
import type { Added, Browsed, Gather } from "./browse";

// What a place on the page did with the leaves of a node: a table appends
// them; a single tag field takes one and refuses more.
export type Received = Added | "onlyOne";

export type Receive = (leaves: Browsed[]) => Received;

// Gathers a node's leaves as the place asks, and hands them to the place
// that asked, if it is still on the page when they arrive, saying what
// happened. Null where nothing can be inserted: no panel, or a program that
// cannot change.
export type Insert = (item: Browsed, receiver: () => Receive | null, gather?: Gather) => void;

export const InsertContext = createContext<Insert | null>(null);

// The node stays here while it is dragged: what travels under a type of its own
// is only a mark drawn for this drag, since another page could drop anything
// under that type. As plain text it is its id, for any other field to take.
const nodeType = "application/x-datarelay-plc-node";
let dragged: { mark: string; item: Browsed } | null = null;

export function dragNode(event: DragEvent, item: Browsed) {
  dragged = { mark: crypto.randomUUID(), item };
  event.dataTransfer.setData(nodeType, dragged.mark);
  event.dataTransfer.setData("text/plain", item.node.address);
  event.dataTransfer.effectAllowed = "copy";
}

// The handlers that let an element take a dropped node, none where nothing
// can be inserted. The receiver is the one of the last drawing when the
// leaves arrive, so a block edited while the PLC answers keeps the edit; a
// place gone from the page by then receives nothing. A place that takes one
// tag asks for two leaves at most: enough to know it was given more.
export function useNodeDrop(receive: Receive, gather?: Gather) {
  const insert = useContext(InsertContext);
  const latest = useRef(receive);
  const mounted = useRef(false);
  useEffect(() => {
    latest.current = receive;
  });
  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  if (insert === null) {
    return {};
  }
  return {
    onDragOver: (event: DragEvent) => {
      if (event.dataTransfer.types.includes(nodeType)) {
        event.preventDefault();
        event.dataTransfer.dropEffect = "copy";
      }
    },
    onDrop: (event: DragEvent) => {
      const mark = event.dataTransfer.getData(nodeType);
      if (dragged === null || mark !== dragged.mark) {
        return;
      }
      const { item } = dragged;
      dragged = null;
      event.preventDefault();
      event.stopPropagation();
      insert(item, () => (mounted.current ? latest.current : null), gather);
    },
  };
}
