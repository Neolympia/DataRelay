import { Fragment, lazy, Suspense, useCallback, useEffect, useState, type ReactNode } from "react";
import { readAccess, send, signOut, type Access, type Capability } from "./access";
import { AccessScreen } from "./AccessScreen";
import { BootMark } from "./BootMark";
import { isLanguage, useI18n } from "./i18n";
import type { Language } from "./i18n/core";
import { LeaveDialog } from "./LeaveDialog";
import { LockedScreen } from "./LockedScreen";
import { LostKeyScreen } from "./LostKeyScreen";
import { setStill } from "./motion";
import { RestartAskedNotice } from "./snapshot/RestartAskedNotice";
import { FirstStartScreen } from "./firstStart/FirstStartScreen";
import { useRoute } from "./route";
import { Loading } from "./Loading";
import { Problem } from "./Problem";
import { Shell, type View } from "./Shell";
import { notice } from "./ui";
import { StationsView } from "./StationsView";
import { usePageTitle } from "./usePageTitle";
import { useSessionWatch } from "./useSessionWatch";

// Nothing behind the page answers without a session, so the page first asks
// who is there: the first start's choice on a fresh installation, the
// sign-in otherwise, and the pages the person may use once somebody is in.
// A signed-in person's language, and whether their page keeps still, are the
// ones kept in their account.
// How often the page asks again while nothing answers, so it comes back by
// itself once the service does.
const RetryMs = 3000;

// The first opening serves the stations' home, the page watched beside the machines;
// every other page after sign-in is fetched when somebody opens it, over the plant's
// network, so the home does not wait for pages it does not show.
const UsersView = lazy(() => import("./UsersView").then((module) => ({ default: module.UsersView })));
const AuditView = lazy(() => import("./AuditView").then((module) => ({ default: module.AuditView })));
const AuditCopyView = lazy(() => import("./auditCopy/AuditCopyView").then((module) => ({ default: module.AuditCopyView })));
const LogAliasesView = lazy(() => import("./logAliases/LogAliasesView").then((module) => ({ default: module.LogAliasesView })));
const BackupView = lazy(() => import("./BackupView").then((module) => ({ default: module.BackupView })));
const CertificatesView = lazy(() => import("./CertificatesView").then((module) => ({ default: module.CertificatesView })));
const AccountView = lazy(() => import("./AccountView").then((module) => ({ default: module.AccountView })));

export default function App() {
  const { setLanguage, t } = useI18n();
  const [access, setAccess] = useState<Access | null>(null);
  const [unreachable, setUnreachable] = useState(false);
  const [attempt, setAttempt] = useState(0);
  const [languageNotSaved, setLanguageNotSaved] = useState(false);
  const [motionNotSaved, setMotionNotSaved] = useState(false);
  const [stillSignedIn, setStillSignedIn] = useState(false);
  const { route, go, leave, leaving } = useRoute();
  const [booting, setBooting] = useState(true);
  const booted = useCallback(() => setBooting(false), []);
  // Somebody signed in has the window named by the page they are on (Shell).
  usePageTitle(access?.user ? null : []);

  const open = useCallback(
    (next: Access) => {
      if (isLanguage(next.user?.language)) {
        // One that does not load leaves the page as it is: the same
        // DataRelay that just answered serves the file, so the next
        // refresh brings it.
        void setLanguage(next.user.language);
      }
      if (next.user) {
        setStill(next.user.still);
      } else {
        setStillSignedIn(false);
      }
      setUnreachable(false);
      setAccess(next);
    },
    [setLanguage],
  );

  // What is on screen stays: a studio that is away for a while must
  // not cost anybody the transaction they were editing. Only a page
  // that has nothing yet says that nothing answers.
  const away = useCallback(() => setUnreachable(true), []);

  const refresh = useCallback(() => {
    readAccess().then(open).catch(away);
  }, [open, away]);

  useEffect(refresh, [refresh, attempt]);
  useSessionWatch(access?.user ?? null, open, away);

  useEffect(() => {
    if (!unreachable) {
      return;
    }
    const timer = setTimeout(() => setAttempt((count) => count + 1), RetryMs);
    return () => clearTimeout(timer);
  }, [unreachable, attempt]);

  // The start's mark lies over whatever the studio's first answer opens.
  const marked = (screen: ReactNode) => (
    <>
      {screen}
      {booting && (
        <BootMark
          answered={access !== null}
          unreachable={unreachable && access === null}
          retryEvery={RetryMs / 1000}
          onRetry={() => setAttempt((count) => count + 1)}
          onDone={booted}
        />
      )}
    </>
  );

  if (access === null) {
    return marked(null);
  }

  if (access.lostKey) {
    return marked(<LostKeyScreen lostKey={access.lostKey} onDone={refresh} />);
  }

  if (access.locked) {
    return marked(<LockedScreen locked={access.locked} onDone={refresh} />);
  }

  if (access.user === null) {
    return marked(
      access.setupRequired || access.restarting ? (
        <FirstStartScreen
          restarting={access.restarting === true}
          accountsMissing={access.accountsMissing === true}
          keyPasswordsOffered={access.keyPasswordsOffered === true}
          onDone={refresh}
        />
      ) : (
        <AccessScreen setup={false} onDone={refresh} />
      ),
    );
  }

  const user = access.user;
  const can = (capability: Capability) => user.capabilities.includes(capability);
  const views: View[] = [
    ...(can("ViewState") ? (["stations"] as const) : []),
    ...(can("ManageCertificates") ? (["certificates"] as const) : []),
    ...(can("ManageUsers") ? (["users"] as const) : []),
    ...(can("ReadAudit") ? (["audit"] as const) : []),
    ...(can("ManageAuditCopy") ? (["auditCopy"] as const) : []),
    ...(can("TranslateLogs") ? (["logAliases"] as const) : []),
    ...(can("TakeSnapshots") || can("ManageKeyCopy") || can("ManageKeyPasswords") ? (["backup"] as const) : []),
    "account",
  ];
  const shown = views.find((candidate) => candidate === route.view) ?? views[0];
  // The language chosen, from the top bar or the account's page, is kept in the account.
  const saveLanguage = (language: Language) => {
    void send("/api/access/language", { language }).then((outcome) => setLanguageNotSaved(!outcome.ok));
  };
  // So is whether the page keeps still, which this page follows at once.
  const saveStill = (still: boolean) => {
    setStill(still);
    void send("/api/access/motion", { still }).then((outcome) => setMotionNotSaved(!outcome.ok));
  };
  const notices = (
    <>
      {stillSignedIn && <Problem>{t("access.stillSignedIn")}</Problem>}
      {languageNotSaved && <p className={notice}>{t("language.notSaved")}</p>}
      {motionNotSaved && <p className={notice}>{t("motion.notSaved")}</p>}
      {can("RestoreSnapshots") && shown !== "backup" && <RestartAskedNotice key={shown} onOpen={() => go("backup")} />}
    </>
  );

  // Another person's page is another: nothing of the one before stays in it.
  return marked(
    <Fragment key={user.name}>
      <Shell
        user={user}
        views={views}
        view={shown}
        onView={(next) => go(next)}
        onLanguage={saveLanguage}
        titled={shown === "stations" && route.station !== null}
        wide={shown === "stations" && (route.station === null || typeof route.inside === "string")}
        onSignOut={() =>
          leave(() => {
            // Asked again either way: a session that had already ended is a refusal too.
            void signOut().then((outcome) => {
              setStillSignedIn(!outcome.ok);
              refresh();
            });
          })
        }
      >
        {/* A page still on its way says so where it will stand. */}
        <Suspense fallback={<Loading>{t("page.loading")}</Loading>}>
          {shown === "stations" ? (
            <StationsView
              me={user.name}
              can={can}
              station={route.station}
              inside={route.inside}
              open={(station, inside) => go("stations", station, inside)}
              onLost={refresh}
              notices={notices}
            />
          ) : shown === "users" ? (
            <UsersView me={user.name} offer={user.offer} switchesFourEyes={can("ManageFourEyes")}>
              {notices}
            </UsersView>
          ) : shown === "audit" ? (
            <AuditView onCopySetUp={can("ManageAuditCopy") ? () => go("auditCopy") : null}>{notices}</AuditView>
          ) : shown === "auditCopy" ? (
            <AuditCopyView>{notices}</AuditCopyView>
          ) : shown === "backup" ? (
            <BackupView me={user.name} can={can}>
              {notices}
            </BackupView>
          ) : shown === "account" ? (
            <AccountView name={user.name} held={{ role: user.role, grants: user.grants }} version={user.version} onLanguage={saveLanguage} onStill={saveStill}>
              {notices}
            </AccountView>
          ) : shown === "certificates" ? (
            <CertificatesView>{notices}</CertificatesView>
          ) : (
            <LogAliasesView>{notices}</LogAliasesView>
          )}
        </Suspense>
      </Shell>
      {leaving && <LeaveDialog {...leaving} />}
    </Fragment>,
  );
}
