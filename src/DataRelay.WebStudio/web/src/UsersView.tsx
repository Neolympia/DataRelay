import { useCallback, useEffect, useState, type ReactNode } from "react";
import { AccountDialog } from "./AccountDialog";
import { AccountRow } from "./AccountRow";
import { FourEyesPlate } from "./fourEyes/FourEyesPlate";
import { useI18n } from "./i18n";
import { Ledger } from "./Ledger";
import { NewPersonDialog } from "./NewPersonDialog";
import { NewServiceDialog } from "./NewServiceDialog";
import { PageFrame } from "./PageFrame";
import type { OfferedRole } from "./roles";
import { listAccounts, type Account } from "./users";
import { Button } from "./Button";
import { field, fieldLabel, hint } from "./ui";

// Below this many accounts the table reads at a glance and a search field is only noise.
const searchFrom = 8;

type Opened = { name: string; fresh: boolean };

type Props = { me: string; offer: OfferedRole[]; switchesFourEyes: boolean; children?: ReactNode };

// Everybody who may use this installation, people first and the systems after them, each
// with its role and grants; an account is changed in its own window, offering what the
// person may give. Only offered to whoever may manage users. Whether a station's change
// takes two of them is said above, and changed there by an owner.
export function UsersView({ me, offer, switchesFourEyes, children }: Props) {
  const { t } = useI18n();
  const [list, setList] = useState<Account[]>([]);
  const [search, setSearch] = useState("");
  const [adding, setAdding] = useState<"person" | "service" | null>(null);
  const [opened, setOpened] = useState<Opened | null>(null);

  const reload = useCallback(() => {
    // A read that fails leaves the list as it was rather than showing an
    // installation with no accounts.
    void listAccounts().then((next) => {
      if (next !== null) {
        setList(next);
      }
    });
  }, []);

  useEffect(reload, [reload]);

  const sought = search.trim().toLowerCase();
  const shown = [...list].filter((account) => account.name.toLowerCase().includes(sought)).sort((a, b) => a.name.localeCompare(b.name));
  const people = shown.filter((account) => !account.service);
  const services = shown.filter((account) => account.service);
  const keySlots = list.some((account) => account.keySlot !== null);
  // The window follows the account as read again, and goes with it.
  const account = opened && list.find((candidate) => candidate.name === opened.name);
  const heads = [
    { label: t("users.name"), wide: true },
    { label: t("users.roleHead") },
    { label: t("users.grantsHead") },
    ...(keySlots ? [{ label: t("users.keySlotHead") }] : []),
  ];
  const ledger = (title: string, accounts: Account[]) =>
    accounts.length > 0 && (
      <Ledger title={title} count={accounts.length} heads={heads}>
        {accounts.map((each) => (
          <AccountRow key={each.name} account={each} isMe={each.name === me} keySlots={keySlots} onOpen={() => setOpened({ name: each.name, fresh: false })} />
        ))}
      </Ledger>
    );

  return (
    <PageFrame
      title={t("nav.users")}
      actions={
        <>
          <Button type="button" look="secondary" sign="addService" onClick={() => setAdding("service")}>
            {t("users.newService")}
          </Button>
          <Button type="button" look="primary" sign="addUser" onClick={() => setAdding("person")}>
            {t("users.newPerson")}
          </Button>
        </>
      }
    >
      {children}
      {list.length > 0 && <FourEyesPlate accounts={list} changes={switchesFourEyes} />}
      {list.length >= searchFrom && (
        <label className={`${fieldLabel} max-w-xs`}>
          <span>{t("users.find")}</span>
          <input className={field} type="search" value={search} onChange={(e) => setSearch(e.target.value)} />
        </label>
      )}
      {list.length > 0 && shown.length === 0 && <p className={hint}>{t("users.noMatch")}</p>}
      {ledger(t("users.peopleHead"), people)}
      {ledger(t("users.servicesHead"), services)}

      {adding === "person" && (
        <NewPersonDialog
          offer={offer}
          onClose={() => setAdding(null)}
          onCreated={() => {
            setAdding(null);
            setSearch("");
            reload();
          }}
        />
      )}
      {adding === "service" && (
        <NewServiceDialog
          offer={offer.filter((offered) => offered.service)}
          onClose={() => setAdding(null)}
          onCreated={(name) => {
            setAdding(null);
            setSearch("");
            setOpened({ name, fresh: true });
            reload();
          }}
        />
      )}
      {account && opened && (
        <AccountDialog
          key={account.name}
          account={account}
          offer={account.service ? offer.filter((offered) => offered.service) : offer}
          fresh={opened.fresh}
          onChange={reload}
          onClose={() => setOpened(null)}
        />
      )}
    </PageFrame>
  );
}
