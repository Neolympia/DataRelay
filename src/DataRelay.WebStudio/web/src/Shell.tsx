import { useRef, type ReactNode } from "react";
import { HeaderMenu, type MenuItem } from "./HeaderMenu";
import { useI18n, type Language } from "./i18n";
import type { Key } from "./i18n/en";
import { LanguagePicker } from "./LanguagePicker";
import { RoleEmblem } from "./RoleEmblem";
import { roleTexts, type Role } from "./roles";
import { tab } from "./ui";
import { usePageTitle } from "./usePageTitle";
import { Wordmark } from "./Wordmark";

export type View = "stations" | "certificates" | "users" | "audit" | "auditCopy" | "logAliases" | "backup" | "account";

// Each page by the name its title and the browser's window carry.
const viewTexts: Record<View, Key> = {
  stations: "nav.stations",
  certificates: "nav.certificates",
  users: "nav.users",
  audit: "nav.audit",
  auditCopy: "nav.auditCopy",
  logAliases: "nav.logAliases",
  backup: "nav.backup",
  account: "nav.account",
};

// The audit's three pages share one tab of the top bar, and are told apart on a row of
// their own under it, by shorter names.
type AuditView = "audit" | "auditCopy" | "logAliases";
const auditTabTexts: Record<AuditView, Key> = { audit: "nav.auditLogTab", auditCopy: "nav.auditCopyTab", logAliases: "nav.logAliasesTab" };
const isAudit = (view: View): view is AuditView => view in auditTabTexts;

type Props = {
  user: { name: string; role: Role };
  views: View[];
  view: View;
  onView: (view: View) => void;
  onLanguage: (language: Language) => void;
  onSignOut: () => void;
  wide?: boolean;
  // Whether the page inside names the window itself, knowing more than the tab.
  titled?: boolean;
  children: ReactNode;
};

// The frame around every page once somebody is in. Only the views the person may use
// are offered at all: a tab that can only answer "not allowed" is noise. The person's own
// page and the way out are in the menu under their name, which stands between their role's
// emblem and its name, so nobody forgets which account they are in with; on a phone the
// pages are a menu named after the one shown.
// Wide is for the pages whose content runs to the edge: the stations' grid, and the
// transaction editor with its long PLC addresses; every other page reads better in a
// narrower column.
export function Shell({ user, views, view, onView, onLanguage, onSignOut, wide = false, titled = false, children }: Props) {
  const { t } = useI18n();
  const main = useRef<HTMLElement>(null);
  usePageTitle(titled ? null : [t(viewTexts[view])]);

  const audits = views.filter(isAudit);
  const tabs = views
    .filter((candidate) => candidate !== "account" && (!isAudit(candidate) || candidate === audits[0]))
    .map((candidate) =>
      isAudit(candidate)
        ? { view: candidate, label: t("nav.auditGroup"), current: isAudit(view) }
        : { view: candidate, label: t(viewTexts[candidate]), current: candidate === view },
    );
  const pages: MenuItem[] = views
    .filter((candidate) => candidate !== "account")
    .map((candidate) => ({ key: candidate, label: t(viewTexts[candidate]), current: candidate === view, onSelect: () => onView(candidate) }));
  const person: MenuItem[] = [
    ...(views.includes("account")
      ? [{ key: "account", label: t("nav.account"), sign: "user" as const, current: view === "account", onSelect: () => onView("account") }]
      : []),
    { key: "signOut", label: t("access.signOut"), sign: "leave" as const, current: false, onSelect: onSignOut },
  ];
  const role = t(roleTexts[user.role].name);
  const shownPage = pages.find((each) => each.current)?.label ?? t(viewTexts[view]);

  return (
    <div className="min-h-screen bg-ground text-text">
      {/* The first stop of Tab, shown only then: past the header's tabs, straight to the page. */}
      <button
        type="button"
        onClick={() => main.current?.focus()}
        className="sr-only focus:not-sr-only focus:absolute focus:left-4 focus:top-4 focus:z-50 focus:border focus:border-line focus:bg-plate focus:px-4 focus:py-2 focus:text-small"
      >
        {t("nav.skip")}
      </button>
      <header className="border-b border-line px-4 sm:px-9">
        <div className="flex flex-wrap items-stretch gap-x-3 sm:gap-x-8 xl:flex-nowrap">
          <Wordmark as="h1" />
          <nav aria-label={t("nav.pages")} className="-mb-px order-last hidden w-full flex-wrap sm:flex xl:order-none xl:w-auto xl:flex-1 xl:flex-nowrap">
            {tabs.map((each) => (
              <button
                key={each.view}
                type="button"
                onClick={() => onView(each.view)}
                aria-current={each.current ? "page" : undefined}
                className={tab(each.current)}
              >
                {each.label}
              </button>
            ))}
          </nav>
          <div
            className={`-mb-px order-last flex w-full border-b-2 font-mono text-label sm:hidden ${view === "account" ? "border-transparent" : "border-acid"}`}
          >
            <HeaderMenu
              shown={<span className="truncate">{shownPage}</span>}
              name={`${t("nav.pages")}: ${shownPage}`}
              current={view !== "account"}
              items={pages}
              align="left"
            />
          </div>
          {/* The name gives way first, on a phone and beside the tabs, so the bar stays one row. */}
          <div className="ml-auto flex min-w-0 grow basis-40 items-center justify-end gap-3 font-mono text-label uppercase text-text-muted sm:grow-0 sm:basis-auto sm:gap-5">
            <HeaderMenu
              shown={
                // The space is not seen: it keeps name and role two words, as the button's name has them.
                <>
                  <RoleEmblem of={user.role} />
                  <span className={`max-w-40 truncate lg:max-w-64 ${view === "account" ? "" : "text-text"}`}>{user.name}</span>{" "}
                  <span className="hidden whitespace-nowrap text-text-muted md:inline">{role}</span>
                </>
              }
              name={`${t("nav.signedInAs", { name: user.name })}, ${role}`}
              current={view === "account"}
              // Where the bar has no room for the role, nor always for the whole name.
              head={
                <li className="border-b border-line px-3 pb-2 pt-1.5 text-small md:hidden">
                  <span className="block text-text [overflow-wrap:anywhere]">{user.name}</span>
                  <span className="block text-text-muted">{role}</span>
                </li>
              }
              items={person}
              align="right"
            />
            <LanguagePicker onChange={onLanguage} />
          </div>
        </div>
        {isAudit(view) && audits.length > 1 && (
          <nav aria-label={t("nav.auditGroup")} className="-mb-px -ml-3.5 hidden flex-wrap sm:flex">
            {audits.map((candidate) => (
              <button
                key={candidate}
                type="button"
                onClick={() => onView(candidate)}
                aria-current={candidate === view ? "page" : undefined}
                className={tab(candidate === view)}
              >
                {t(auditTabTexts[candidate])}
              </button>
            ))}
          </nav>
        )}
      </header>
      <main ref={main} tabIndex={-1} className={`focus:outline-hidden space-y-5 px-4 py-6 sm:px-9 ${wide ? "max-w-[1800px]" : "max-w-6xl"}`}>
        {children}
      </main>
    </div>
  );
}
