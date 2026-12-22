import { act, fireEvent, screen } from "@testing-library/react";
import { describe, expect, it, vi } from "vitest";
import { BootMark } from "./BootMark";
import { I18nProvider } from "./i18n";
import { setStill } from "./motion";
import { show } from "./testing";

// How long the whole mark lasts: noise, ten places spelt, the whole mark
// held, a step every 32 ms.
const wholeMs = (4 + 10 + 5) * 32;

const mark = () => document.querySelector("[data-boot-mark]")?.textContent ?? null;

// Shown on a studio that has answered, the page comes at once, with no mark.
async function expectPageAtOnce() {
  const done = vi.fn();
  show(<BootMark answered={true} unreachable={false} retryEvery={3} onRetry={() => {}} onDone={done} />);
  await act(() => vi.advanceTimersByTimeAsync(0));
  expect([done.mock.calls.length, mark()]).toEqual([1, null]);
}

describe("BootMark", () => {
  // A studio that answers at once still gets the whole mark, about 600 ms,
  // and the page only after it. Risk: a mark never seen on a local network,
  // or one that keeps the page hidden after it has ended.
  it("plays whole even when the studio answers at once", async () => {
    vi.useFakeTimers();
    const done = vi.fn();
    show(<BootMark answered={true} unreachable={false} retryEvery={3} onRetry={() => {}} onDone={done} />);
    await act(() => vi.advanceTimersByTimeAsync(wholeMs - 1));
    expect(done).not.toHaveBeenCalled();
    expect(mark()).toBe("DATA/RELAY");
    await act(() => vi.advanceTimersByTimeAsync(1));
    expect(done).toHaveBeenCalledOnce();
  });

  // Once seen in a tab, the mark is not played again there: the page shows
  // as soon as the studio answers. Risk: 600 ms paid at every reload by
  // somebody who works in the studio all day.
  it("plays once in a tab", async () => {
    vi.useFakeTimers();
    const first = show(<BootMark answered={true} unreachable={false} retryEvery={3} onRetry={() => {}} onDone={() => {}} />);
    await act(() => vi.advanceTimersByTimeAsync(wholeMs));
    first.unmount();
    await expectPageAtOnce();
  });

  // On a page its person chose to keep still there is no mark and no wait:
  // the page shows as soon as the studio answers. Risk: motion forced on
  // somebody who asked for none, or a wait added for nothing.
  it("is not played on a page kept still", async () => {
    vi.useFakeTimers();
    setStill(true);
    try {
      await expectPageAtOnce();
    } finally {
      setStill(false);
    }
  });

  // A key or a click ends the mark once the studio has answered, and not
  // before, when there would be no page to show. Risk: a person made to
  // watch it, or an empty page shown under a skipped mark.
  it("is skipped by a key once the studio has answered", () => {
    vi.useFakeTimers();
    const done = vi.fn();
    const shownMark = show(<BootMark answered={false} unreachable={false} retryEvery={3} onRetry={() => {}} onDone={done} />);
    fireEvent.keyDown(window, { key: "Escape" });
    expect(done).not.toHaveBeenCalled();
    shownMark.rerender(
      <I18nProvider>
        <BootMark answered={true} unreachable={false} retryEvery={3} onRetry={() => {}} onDone={done} />
      </I18nProvider>,
    );
    fireEvent.pointerDown(window);
    expect(done).toHaveBeenCalled();
  });

  // While the studio does not answer, the noise stops on the whole name and
  // the page says that nothing answers. Risk: a mark that runs for ever and
  // reads as a page still loading.
  it("stops on the whole name while the studio does not answer", async () => {
    vi.useFakeTimers();
    show(<BootMark answered={false} unreachable={true} retryEvery={3} onRetry={() => {}} onDone={() => {}} />);
    await act(() => vi.advanceTimersByTimeAsync(wholeMs * 3));
    expect(mark()).toBe("DATA/RELAY");
    expect(screen.getByText(/DataRelay is not answering/)).toBeTruthy();
  });

  // While nothing answers, the screen says how often it asks again and asks at
  // once on a press of its button. Risk: somebody who has just started the
  // service left waiting, with nothing to press, for a page that asks on its own.
  it("asks again at once on Try now while the studio does not answer", () => {
    const retry = vi.fn();
    show(<BootMark answered={false} unreachable={true} retryEvery={3} onRetry={retry} onDone={() => {}} />);
    expect(screen.getByText("Trying again every 3 s")).toBeTruthy();
    fireEvent.click(screen.getByRole("button", { name: "Try now" }));
    expect(retry).toHaveBeenCalledOnce();
  });
});
