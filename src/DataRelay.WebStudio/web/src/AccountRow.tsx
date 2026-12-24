import { useI18n } from "./i18n";
import { ledgerCell, ledgerRow } from "./Ledger";
import { RoleEmblem } from "./RoleEmblem";
import { grantTexts, roleTexts } from "./roles";
import type { Account } from "./users";

type Props = { account: Account; isMe: boolean; keySlots: boolean; onOpen: () => void };

// One account in the users' table: its role, after its emblem, and the grants on top of it. An account the person manages opens its window with one click on the
// row, its name the button stretched over it; any other - their own, a peer's, a higher
// role's - is only read.
export function AccountRow({ account, isMe, keySlots, onOpen }: Props) {
  const { t } = useI18n();
  const name = "text-row font-semibold text-text";

  return (
    <tr className={`${ledgerRow} xl:align-middle`}>
      <td className={`${ledgerCell} max-xl:basis-full`}>
        {account.managed ? (
          <button type="button" onClick={onOpen} className={`min-h-8 text-left ${name} after:absolute after:inset-0 after:content-[''] finger:min-h-11`}>
            {account.name}
          </button>
        ) : (
          <span className={name}>{account.name}</span>
        )}
        {(isMe || account.service) && (
          <span className="ml-3 font-mono text-label text-text-dim">{isMe ? t("users.you") : t("users.keyCount", { count: account.keys?.length ?? 0 })}</span>
        )}
      </td>
      <td className={`${ledgerCell} text-small text-text`}>
        <span className="flex items-center gap-3">
          <RoleEmblem of={account.role} />
          {t(roleTexts[account.role].name)}
        </span>
      </td>
      <td className={`${ledgerCell} text-small text-text-muted`}>{account.grants.map((grant) => t(grantTexts[grant].name)).join(", ")}</td>
      {keySlots && <KeySlotCell slot={account.keySlot} />}
    </tr>
  );
}

// Whether this person's password opens the data key, in a short word in its column and
// in the whole sentence where the row folds; nothing for whoever has no slot.
function KeySlotCell({ slot }: { slot: boolean | null }) {
  const { t } = useI18n();
  if (slot === null) {
    return <td className={`${ledgerCell} max-xl:hidden`} />;
  }
  return (
    <td
      className={`${ledgerCell} font-mono text-label uppercase max-xl:basis-full max-xl:font-sans max-xl:text-small max-xl:normal-case ${slot ? "text-acid" : "text-text-muted"}`}
    >
      <span className="max-xl:hidden" title={t(slot ? "users.keySlot" : "users.keySlotComing")}>
        {t(slot ? "users.keySlotShort" : "users.keySlotComingShort")}
      </span>
      <span className="xl:hidden">{t(slot ? "users.keySlot" : "users.keySlotComing")}</span>
    </td>
  );
}
