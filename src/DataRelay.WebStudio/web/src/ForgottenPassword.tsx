import { useId, useState } from "react";
import { useI18n } from "./i18n";
import { OpenSign } from "./OpenSign";
import { hint } from "./ui";

// Typed at a terminal, so never translated.
const recoverCommand = "DataRelay accounts recover <name>";

// Who sets a new password, under the sign-in: the page itself never does, and says the same
// whatever name is typed above, so it tells nobody which accounts there are.
export function ForgottenPassword() {
  const { t } = useI18n();
  const id = useId();
  const [open, setOpen] = useState(false);

  return (
    <div>
      <button
        type="button"
        aria-expanded={open}
        aria-controls={open ? id : undefined}
        className="flex min-h-11 items-center gap-3 text-left text-small text-text-muted hover:text-text"
        onClick={() => setOpen(!open)}
      >
        <OpenSign open={open} />
        {t("access.forgot")}
      </button>
      {open && (
        <div id={id} className={`space-y-3 pt-2 ${hint}`}>
          <p>{t("access.forgotAsk")}</p>
          <p>{t("access.forgotOwner")}</p>
          <code className="block bg-ground px-3 py-2 font-mono text-label text-text select-all [overflow-wrap:anywhere]">{recoverCommand}</code>
        </div>
      )}
    </div>
  );
}
