import { screen, within } from "@testing-library/react";
import { userEvent } from "@testing-library/user-event";
import { describe, expect, it, vi } from "vitest";
import { Shell, type View } from "./Shell";
import { show } from "./testing";

// The frame names the window after the tab shown, unless the page inside
// names it itself: the frame's name, set after the page's, would otherwise
// take its place whenever both appear at once, as when a station's address
// is opened directly. Risk: a window called after the tab when a station or
// one of its transactions is shown.
describe("Shell", () => {
  function frame(titled: boolean) {
    document.title = "Set by the page";
    show(
      <Shell
        user={{ name: "Founder", role: "Owner" }}
        views={["stations", "users"]}
        view="users"
        onView={() => {}}
        onLanguage={() => {}}
        onSignOut={() => {}}
        titled={titled}
      >
        <p>Page</p>
      </Shell>,
    );
  }

  // With no page naming it, the window is named after the tab, then the
  // studio. Risk: every tab of the browser called the same.
  it("names the window after the tab", () => {
    frame(false);
    expect(document.title).toBe("Users · DataRelay Studio");
  });

  // A page that names the window keeps the name it gave, the frame's never
  // taking its place. Risk: a station's window called after its tab.
  it("leaves the name to a page that gives one", () => {
    frame(true);
    expect(document.title).toBe("Set by the page");
  });
});

describe("Shell's tabs and menus", () => {
  function frame(views: View[], view: View, onView = vi.fn(), onSignOut = vi.fn()) {
    show(
      <Shell user={{ name: "Founder", role: "Owner" }} views={views} view={view} onView={onView} onLanguage={() => {}} onSignOut={onSignOut}>
        <p>Page</p>
      </Shell>,
    );
    return { onView, onSignOut, pages: screen.getByRole("navigation", { name: "Pages" }) };
  }

  // Rule: the audit's pages share one Audit tab, which opens the first of them
  // the person may use, and a row under the bar names them only while one is
  // shown and the person has more than one. Risk: three tabs for one subject
  // crowding the bar, or a row offering a single page, already shown.
  it("folds the audit's pages into one tab, with a row only for more than one", async () => {
    const user = userEvent.setup();
    const { onView, pages } = frame(["stations", "auditCopy", "logAliases", "account"], "logAliases");

    expect(
      within(pages)
        .getAllByRole("button")
        .map((each) => each.textContent),
    ).toEqual(["Stations", "Audit"]);
    expect(within(pages).getByRole("button", { name: "Audit" }).getAttribute("aria-current")).toBe("page");
    const row = screen.getByRole("navigation", { name: "Audit" });
    expect(
      within(row)
        .getAllByRole("button")
        .map((each) => each.textContent),
    ).toEqual(["Copy", "Aliases"]);
    expect(within(row).getByRole("button", { name: "Aliases" }).getAttribute("aria-current")).toBe("page");

    await user.click(within(pages).getByRole("button", { name: "Audit" }));
    expect(onView).toHaveBeenCalledWith("auditCopy");
  });

  // Rule: with a single audit page there is no row under the bar. Risk: a
  // row of one tab repeating the page's own title.
  it("offers no row for a single audit page", () => {
    frame(["stations", "audit", "account"], "audit");

    expect(screen.queryByRole("navigation", { name: "Audit" })).toBeNull();
  });

  // Rule: My account and Sign out are in the menu under the person's name,
  // never among the tabs; the menu opens on a click, its items are plain
  // buttons, and Escape closes it with the focus back on its button. Risk: a
  // sign-out that nobody finds, or a menu a keyboard cannot leave.
  it("keeps My account and Sign out in the person menu", async () => {
    const user = userEvent.setup();
    const { onView, onSignOut, pages } = frame(["stations", "account"], "stations");
    expect(within(pages).queryByRole("button", { name: "My account" })).toBeNull();
    const person = screen.getByRole("button", { name: "Signed in as Founder, Owner" });

    await user.click(person);
    await user.click(screen.getByRole("button", { name: "My account" }));
    expect(onView).toHaveBeenCalledWith("account");
    expect(screen.queryByRole("button", { name: "Sign out" })).toBeNull();

    await user.click(person);
    await user.keyboard("{Escape}");
    expect(screen.queryByRole("button", { name: "Sign out" })).toBeNull();
    expect(document.activeElement).toBe(person);

    await user.click(person);
    await user.click(screen.getByRole("button", { name: "Sign out" }));
    expect(onSignOut).toHaveBeenCalled();
  });

  // Rule: the bar says the role of whoever is signed in, in words beside the
  // name and in the button's own name, and the menu says both again at its head,
  // for a phone, where the bar has the emblem and may cut the name. Risk: a person with two
  // accounts who takes the one that may change a station for the one that only
  // looks, or a role told by a drawing alone.
  it("says the role of the person signed in", async () => {
    const user = userEvent.setup();
    frame(["stations", "account"], "stations");
    const person = screen.getByRole("button", { name: "Signed in as Founder, Owner" });
    expect(within(person).getByText("Owner")).toBeTruthy();

    await user.click(person);
    const menu = within(screen.getByRole("list"));
    expect(menu.getByText("Founder")).toBeTruthy();
    expect(menu.getByText("Owner")).toBeTruthy();
  });
});
