// Mechanical guard over the comments: a comment states a reason, and never
// points at the project's history (a phase of work, an uncertainty or audit
// number, a note kept outside the repository, who decided and when), which a
// reviewer cannot follow. Only comments are read: code and string literals may
// hold anything. Markdown is not read here: its text is all prose, and
// documents have a guard of their own.
//
// Usage: node scripts/comment-guards.mjs [folder...]
// Prints path:line: match for each reference and exits 1 if there is any.

import { isMain, read, trackedFiles } from "./repository.mjs";

// This file and its tests spell out what they look for.
const exempt = new Set(["scripts/comment-guards.mjs", "tests/scripts/comment-guards.test.mjs"]);

const months = "January|February|March|April|May|June|July|August|September|October|November|December";

const patterns = [
    // A phase of the work, such as A3, C4, A10 or M2; a code never runs on
    // into a dash, which keeps a range like A1-B2 out.
    /\b[ACM]\d{1,2}[a-z]?\b(?!-)/g,
    /\b(?:V|AU)-\d{3}\b/g,
    /\b(?:as )?the user (?:decided|chose|asked|agreed|wants)\b/gi,
    /\b(?:decided|chosen) (?:by|with) (?:the user|Claude)\b/gi,
    /\b(?:user|Claude)'s (?:choice|decision)\b/gi,
    // Not "session": a sign-in and a link to a PLC both have one.
    /\b(?:milestone|handover)s?\b/gi,
    /\b(?:decisioni|consegna|storia|da-verificare|audit|roadmap|distillazione|piano-separazione-e-audit)\.md\b/g,
    /\bCLAUDE\.local\.md\b/g,
    new RegExp(`\\b\\d{1,2} (?:${months}) 20\\d\\d\\b`, "g"),
    /\b20\d\d-\d\d-\d\d\b/g,
    /\blocal\/(?:docs|plans|claude|scripts)\//g,
];

/**
 * The comments of a text, as their offset and their text.
 * @param {string} text
 * @param {string} path
 * @returns {Array<{start: number, text: string}>}
 */
function comments(text, path) {
    if (/\.(?:props|csproj|slnx|resx|config|html)$/.test(path)) {
        return [...text.matchAll(/<!--[\s\S]*?(?:-->|$)/g)].map((m) => ({ start: m.index, text: m[0] }));
    }
    if (/(?:\.(?:sh|ps1|ya?ml)|(?:^|\/)\.(?:editorconfig|gitignore))$/.test(path)) {
        return hashComments(text);
    }
    return slashComments(text, /\.(?:js|mjs|ts|tsx)$/.test(path), path.endsWith(".cs"), path.endsWith(".css"));
}

/** @param {string} text */
function hashComments(text) {
    const found = [];
    let i = 0;
    while (i < text.length) {
        const c = text[i];
        // A quote opens a string only where a value starts, so the
        // apostrophe of a word, the editor's, leaves the rest as it is.
        if ((c === "'" || c === '"') && (i === 0 || /[\s=(:,[${-]/.test(text[i - 1]))) {
            i = skipQuoted(text, i, c, c === '"');
        } else if (c === "#" && (i === 0 || /\s/.test(text[i - 1]))) {
            const end = lineEnd(text, i);
            found.push({ start: i, text: text.slice(i, end) });
            i = end;
        } else {
            i += c === "\\" ? 2 : 1;
        }
    }
    return found;
}

/**
 * C#, JavaScript and CSS share // and /* *\/; what differs is the literals
 * that may hold those characters without starting a comment.
 * @param {string} text
 * @param {boolean} javascript
 * @param {boolean} csharp
 * @param {boolean} css which has no // comment
 */
function slashComments(text, javascript, csharp, css) {
    const found = [];
    let i = 0;
    while (i < text.length) {
        const c = text[i];
        const next = text[i + 1];
        if (c === "/" && next === "/" && !css) {
            const end = lineEnd(text, i);
            found.push({ start: i, text: text.slice(i, end) });
            i = end;
        } else if (c === "/" && next === "*") {
            const close = text.indexOf("*/", i + 2);
            const end = close < 0 ? text.length : close + 2;
            found.push({ start: i, text: text.slice(i, end) });
            i = end;
        } else if (csharp && c === '"' && text.startsWith('"""', i)) {
            // A raw string closes with as many quotes as it opened with.
            const quotes = /^"+/.exec(text.slice(i))[0];
            const close = text.indexOf(quotes, i + quotes.length);
            i = close < 0 ? text.length : close + quotes.length;
        } else if (csharp && c === "@" && (next === '"' || (next === "$" && text[i + 2] === '"'))) {
            i = skipQuoted(text, text.indexOf('"', i), '"', false);
        } else if ((c === '"' || c === "'") && /\w/.test(text[i - 1] ?? "")) {
            // No literal starts right after a letter or a digit: this is the
            // apostrophe of a word in the text of a page, as in "Don't".
            i++;
        } else if (c === '"' || c === "'" || (javascript && c === "`")) {
            // A plain literal never spans lines, so a literal misread, as the
            // end of an interpolated string holding quotes, costs one line.
            i = skipQuoted(text, i, c, true, c !== "`");
        } else if (javascript && c === "/" && startsRegex(text, i)) {
            i = skipRegex(text, i);
        } else {
            i++;
        }
    }
    return found;
}

/**
 * The offset after a quoted literal; without escapes a doubled quote is
 * the quote itself, as in a C# verbatim string.
 * @param {string} text
 * @param {number} open
 * @param {string} quote
 * @param {boolean} escapes
 * @param {boolean} [oneLine] whether the literal ends with its line
 */
function skipQuoted(text, open, quote, escapes, oneLine = false) {
    let i = open + 1;
    while (i < text.length) {
        if (oneLine && text[i] === "\n") {
            return i;
        } else if (escapes && text[i] === "\\") {
            i += 2;
        } else if (text[i] === quote) {
            if (!escapes && text[i + 1] === quote) {
                i += 2;
            } else {
                return i + 1;
            }
        } else {
            i++;
        }
    }
    return i;
}

// A slash starts a regular expression where a value is expected, which is
// after an operator or an opening bracket, or at the start of a statement.
/**
 * @param {string} text
 * @param {number} slash
 */
function startsRegex(text, slash) {
    // The closing tag of a page's markup, as in </p>.
    if (text[slash - 1] === "<") {
        return false;
    }
    const before = text.slice(0, slash).trimEnd();
    return before === "" || /[(,=:[!&|?{};+\-*%<>~^]$/.test(before) || /\b(?:return|typeof|case|of|in)$/.test(before);
}

/**
 * @param {string} text
 * @param {number} slash
 */
function skipRegex(text, slash) {
    let i = slash + 1;
    let inClass = false;
    while (i < text.length && text[i] !== "\n") {
        const c = text[i];
        if (c === "\\") {
            i += 2;
            continue;
        }
        if (c === "[") {
            inClass = true;
        } else if (c === "]") {
            inClass = false;
        } else if (c === "/" && !inClass) {
            return i + 1;
        }
        i++;
    }
    return i;
}

/**
 * @param {string} text
 * @param {number} from
 */
function lineEnd(text, from) {
    const end = text.indexOf("\n", from);
    return end < 0 ? text.length : end;
}

/**
 * The references to the project's history inside the comments of a file.
 * @param {string} text
 * @param {string} path the file's path, whose extension says how comments are written
 * @returns {Array<{line: number, match: string}>}
 */
export function processReferences(text, path) {
    const found = [];
    for (const comment of comments(text, path)) {
        for (const pattern of patterns) {
            for (const m of comment.text.matchAll(pattern)) {
                found.push({ offset: comment.start + m.index, match: m[0] });
            }
        }
    }
    return found
        .sort((a, b) => a.offset - b.offset)
        .map(({ offset, match }) => ({ line: text.slice(0, offset).split("\n").length, match }));
}

function main() {
    const folders = process.argv.slice(2).map((folder) => folder.replace(/\/$/, "") + "/");
    const files = trackedFiles()
        .filter((path) => /(?:\.(?:cs|js|mjs|ts|tsx|css|sh|ps1|ya?ml|props|csproj|slnx|resx|config|html)|(?:^|\/)\.(?:editorconfig|gitignore))$/.test(path))
        .filter((path) => !exempt.has(path))
        .filter((path) => folders.length === 0 || folders.some((folder) => path.startsWith(folder)));
    let any = false;
    for (const path of files) {
        const text = read(path);
        if (text === null) {
            continue;
        }
        for (const { line, match } of processReferences(text, path)) {
            console.log(`${path}:${line}: ${match}`);
            any = true;
        }
    }
    process.exitCode = any ? 1 : 0;
}

if (isMain(import.meta.url)) {
    main();
}
