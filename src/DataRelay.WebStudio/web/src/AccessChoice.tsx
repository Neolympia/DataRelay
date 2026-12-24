import { useId } from "react";
import { useI18n } from "./i18n";
import type { Key } from "./i18n/en";
import { RoleEmblem } from "./RoleEmblem";
import { grantTexts, roleTexts, type OfferedRole, type Role, type RoleAndGrants } from "./roles";

type Props = { offer: OfferedRole[]; value: RoleAndGrants; onChange: (access: RoleAndGrants) => void };

// One role, chosen by its emblem and name among those the person may give, then the grants
// that add to it: each a row the whole of a 44px target, with a line on what it allows, so
// whoever gives it sees what they are giving. Choosing another role keeps only the grants
// that still fit it.
export function AccessChoice({ offer, value, onChange }: Props) {
  const { t } = useI18n();
  const group = useId();
  const fitting = offer.find((offered) => offered.role === value.role)?.grants ?? [];
  const row = "flex min-h-11 cursor-pointer items-start gap-3 py-2 text-small";
  const words = (texts: { name: Key; hint: Key }) => (
    <span className="sm:flex sm:flex-wrap sm:items-baseline sm:gap-x-3">
      <span className="block font-medium text-text">{t(texts.name)}</span>
      <span className="block text-text-muted">{t(texts.hint)}</span>
    </span>
  );

  function choose(role: Role) {
    const next = offer.find((offered) => offered.role === role)?.grants ?? [];
    onChange({ role, grants: value.grants.filter((grant) => next.includes(grant)) });
  }

  return (
    <div className="space-y-3">
      <fieldset className="min-w-0">
        <legend className="pb-1 font-mono text-label uppercase text-text-dim">{t("users.roleHead")}</legend>
        {offer.map(({ role }) => (
          <label key={role} className={row}>
            <input
              type="radio"
              name={group}
              className="mt-0.5 size-5 shrink-0 cursor-pointer accent-acid"
              checked={value.role === role}
              onChange={() => choose(role)}
            />
            <RoleEmblem of={role} className="-my-0.5" />
            {words(roleTexts[role])}
          </label>
        ))}
      </fieldset>
      {fitting.length > 0 && (
        // The rule stands on a box of its own: on the fieldset it would cross its legend.
        <div className="border-t border-line-strong pt-3">
          <fieldset className="min-w-0">
            <legend className="pb-1 font-mono text-label uppercase text-text-dim">{t("users.grantsHead")}</legend>
            {fitting.map((grant) => (
              <label key={grant} className={row}>
                <input
                  type="checkbox"
                  className="mt-0.5 size-5 shrink-0 cursor-pointer accent-acid"
                  checked={value.grants.includes(grant)}
                  onChange={(event) =>
                    onChange({ ...value, grants: event.target.checked ? [...value.grants, grant] : value.grants.filter((held) => held !== grant) })
                  }
                />
                {words(grantTexts[grant])}
              </label>
            ))}
          </fieldset>
        </div>
      )}
    </div>
  );
}
