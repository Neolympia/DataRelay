// Fails the build when a package bundled into the page carries a licence the
// product cannot ship under Apache 2.0. Vite writes the list with each
// package's licence text; this reads the licence it names in each heading.
// A package with no licence field is only accepted once its LICENSE file has
// been read by a person and the package is named below with what it says. A
// package published without its licence's text, which MIT asks to travel with
// every copy, gets it from its own repository, kept in the folder beside this file.
import { existsSync, readFileSync, writeFileSync } from "node:fs";
import process from "node:process";

const allowed = new Set(["MIT", "ISC", "BSD-2-Clause", "BSD-3-Clause", "Apache-2.0", "0BSD"]);
const readByHand = new Map([["valid-url", "MIT"]]);
const textKeptHere = new Map([["@microsoft/signalr", "signalr.txt"]]);

const notices = "../wwwroot/third-party-notices.md";
const listed = readFileSync(notices, "utf8");
const headings = listed.match(/^## .+$/gm) ?? [];
const refused = headings.filter((heading) => {
  const [, name, licence] = /^## (\S+) - \S+(?: \((.+)\))?$/.exec(heading) ?? [];
  return !allowed.has(licence ?? readByHand.get(name));
});

const completed = listed.replace(/^## (\S+) - .+$(?=\s*(?:^## \S+ - |(?![\s\S])))/gm, (heading, name) => {
  const kept = textKeptHere.get(name);
  if (kept === undefined) {
    refused.push(`${heading}: its licence's text is not in the package.`);
    return heading;
  }
  return `${heading}\n\n${readFileSync(new URL(`licences/${kept}`, import.meta.url), "utf8").trim()}`;
});
writeFileSync(notices, completed);

// The fonts are files of ours rather than packages, so Vite does not list them;
// the Open Font License asks for its text to travel with every copy.
for (const font of ["barlow", "jetbrains-mono"]) {
  if (!existsSync(`../wwwroot/font-licences/${font}.txt`)) {
    console.error(`The licence of the font ${font} is not in the page.`);
    process.exit(1);
  }
}

if (headings.length === 0 || refused.length > 0) {
  console.error(headings.length === 0 ? "No bundled package is listed: the licence file was not written." : refused.join("\n"));
  process.exit(1);
}
