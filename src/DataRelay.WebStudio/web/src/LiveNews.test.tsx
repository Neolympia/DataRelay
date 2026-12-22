import { act, screen } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import type { EngineSnapshot, StationStatus } from "./engine";
import { I18nProvider } from "./i18n";
import { LiveNews, sayEvery } from "./LiveNews";
import { show } from "./testing";

const plant = (statuses: Record<string, StationStatus>): EngineSnapshot => ({
  version: 1,
  stations: Object.entries(statuses).map(([name, status]) => ({
    name,
    address: "",
    status,
    since: "2026-01-01T00:00:00Z",
    lastConnectionError: null,
    warnings: [],
    transactions: [],
  })),
});

// Renders the news of a plant and DataRelay's link to it, each change after
// the first one given to the same component, and lets the time pass.
function newsOf(snapshot: EngineSnapshot | null, online: boolean) {
  const view = show(<LiveNews snapshot={snapshot} online={online} />);
  const status = screen.getByRole("status");
  const wait = (ms: number) =>
    act(() => {
      vi.advanceTimersByTime(ms);
    });
  const change = (next: EngineSnapshot | null, nowOnline: boolean) => {
    view.rerender(
      <I18nProvider>
        <LiveNews snapshot={next} online={nowOnline} />
      </I18nProvider>,
    );
    wait(0);
  };
  return { said: () => status.textContent, change, wait };
}

describe("LiveNews", () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });
  afterEach(() => {
    vi.useRealTimers();
  });

  // The first news is said at once; what follows within the pause is said
  // together once it is over, naming the first three changes and counting
  // the rest; then the status is emptied so the same news can be said again.
  // Risk: a plant that changes in bursts making a screen reader talk without
  // end, or a change said once and never again.
  it("says the first news at once and the next together after a pause", () => {
    const news = newsOf(plant({ A: "Connected", B: "Connected", C: "Connected", D: "Connected", E: "Connected" }), true);

    news.change(plant({ A: "Waiting", B: "Connected", C: "Connected", D: "Connected", E: "Connected" }), true);
    expect(news.said()).toBe("A is no longer connected to its PLC.");

    news.change(plant({ A: "Waiting", B: "Waiting", C: "Waiting", D: "Waiting", E: "Waiting" }), true);
    expect(news.said()).toBe("A is no longer connected to its PLC.");
    news.wait(sayEvery / 2);
    expect(news.said()).toBe("");
    news.wait(sayEvery / 2);
    expect(news.said()).toBe(
      "B is no longer connected to its PLC. C is no longer connected to its PLC. D is no longer connected to its PLC. And 1 more change.",
    );
  });

  // DataRelay going away and coming back is said; the link made at opening
  // is not. Risk: a screen reader user who never learns that what the page
  // shows has stopped moving.
  it("says DataRelay going away and coming back, not its first answer", () => {
    const news = newsOf(null, false);
    news.change(null, true);
    news.wait(sayEvery);
    expect(news.said()).toBe("");

    news.change(null, false);
    expect(news.said()).toBe("DataRelay is not answering; reconnecting.");
    news.change(null, true);
    news.wait(sayEvery);
    expect(news.said()).toBe("DataRelay answers again.");
  });
});
