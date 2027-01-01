#!/usr/bin/env bash
# Whether a DataRelay just started serves its page and the page's own script:
# a program published without the page's files answers too, with a blank page.
# It waits up to a minute for the first answer. The certificate is not
# checked, since DataRelay makes its own.
#
# Usage: scripts/check-page.sh <address>     such as https://localhost:5443

set -euo pipefail
address="${1:?usage: scripts/check-page.sh <address>}"
ask=(curl --insecure --fail --silent --show-error)

page="$("${ask[@]}" --retry 30 --retry-delay 2 --retry-all-errors "$address/")"
if [[ ! "$page" =~ assets/index-[^\"]+\.js ]]; then
    echo "$address answers with a page that names no script" >&2
    exit 1
fi
"${ask[@]}" "$address/${BASH_REMATCH[0]}" >/dev/null
echo "$address serves the page and ${BASH_REMATCH[0]}"
