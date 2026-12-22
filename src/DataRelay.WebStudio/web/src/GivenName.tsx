import { Fragment } from "react";

// A name a person gave a station or a transaction, shown as it was written: a
// browser's translator leaves it alone, since "Store" names a transaction,
// not a shop. A thing not named yet shows a stand-in in the page's words
// instead, which is translated as any other text.
export function GivenName({ name, named }: { name: string; named: boolean }) {
  return named ? <span translate="no">{name}</span> : name;
}

// Several given names as one list in the page's language: each name left as
// it was written, the words between them ("and", the commas) as the page
// writes them, which a translator may then translate.
export function GivenNames({ names, language }: { names: string[]; language: string }) {
  return new Intl.ListFormat(language, { type: "conjunction" })
    .formatToParts(names)
    .map((part, index) => <Fragment key={index}>{part.type === "element" ? <span translate="no">{part.value}</span> : part.value}</Fragment>);
}
