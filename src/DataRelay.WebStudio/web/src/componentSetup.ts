import { cleanup } from "@testing-library/react";
import { afterEach, beforeEach, vi } from "vitest";

// jsdom has no media queries: the screen here asks for nothing.
beforeEach(() => {
  vi.stubGlobal("matchMedia", (query: string) => ({
    matches: false,
    media: query,
    onchange: null,
    addEventListener: () => {},
    removeEventListener: () => {},
    addListener: () => {},
    removeListener: () => {},
    dispatchEvent: () => false,
  }));
  // Nor a layout, so nothing in it ever changes size.
  vi.stubGlobal(
    "ResizeObserver",
    class {
      observe() {}
      disconnect() {}
    },
  );
});

// jsdom has no modal dialogs: here showModal and close only open and close
// one. What the browser adds - the focus taken in and given back, Tab kept
// inside, Escape - is tried in the real browsers by e2e/dialogs.spec.ts.
HTMLDialogElement.prototype.showModal = function (this: HTMLDialogElement) {
  this.open = true;
};
HTMLDialogElement.prototype.close = function (this: HTMLDialogElement) {
  this.open = false;
};

// Testing Library unmounts what a test rendered by itself only where Vitest's
// globals are on, and here they are off: without this, each test would find
// the screens of those before it.
// A mark seen in one test is not seen in the next: each starts as a new tab.
afterEach(() => {
  cleanup();
  sessionStorage.clear();
  vi.unstubAllGlobals();
  vi.useRealTimers();
});
