import { MinPasswordLength } from "./access";
import { useI18n } from "./i18n";
import { type Pair, pairReady, PasswordPair } from "./PasswordPair";
import { caption } from "./ui";

// Its length is all the server asks of an account's password, counted as it counts it.
const longEnough = (password: string) => password.length >= MinPasswordLength;

// Whether the server would take it, so it is never sent before it can pass.
export function accountPasswordReady(pair: Pair): boolean {
  return pairReady(pair) && longEnough(pair.password);
}

type Props = { value: Pair; onChange: (pair: Pair) => void; label?: string; floating?: boolean };

// A new password for an account, wherever one is chosen: the first account's, a new
// person's, one set for somebody else, one's own.
export function AccountPassword({ value, onChange, label, floating }: Props) {
  const { t } = useI18n();

  return (
    <div className="space-y-1">
      <PasswordPair
        value={value}
        onChange={onChange}
        label={label}
        floating={floating}
        rules={[{ text: t("copyPassword.rule.tooShort", { min: MinPasswordLength }), met: longEnough(value.password) }]}
      />
      <p className={caption}>{t("access.passwordHint")}</p>
    </div>
  );
}
