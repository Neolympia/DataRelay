# Security policy

DataRelay sits between PLCs and SQL Server on real machines, so a
vulnerability in it can reach a plant. Please report one privately, never in
a public issue, discussion or pull request.

## Reporting a vulnerability

Use GitHub's private vulnerability reporting: on this repository, the
**Security** tab, then **Report a vulnerability**. Only the maintainers see
the report. Please include:

- the version, as `DataRelay --version` prints it, and the operating system;
- what an attacker needs (network access to which port, an account with
  which role, access to the computer DataRelay runs on);
- the steps to reproduce it, and what they reach;
- whether it has been disclosed anywhere else.

## What happens next

The report is acknowledged, confirmed or declined with the reason, and,
when confirmed, fixed in a new release. The fix is published with a GitHub
security advisory that describes the problem and the versions affected, and
credits the reporter unless they prefer otherwise. Please keep the
vulnerability private until the advisory is out.

## Supported versions

Until 1.0.0 security fixes go into the next release only: there is no older
line that receives them, so the way to a fix is to update to the latest
release.

## What is in scope

DataRelay itself: the engine, the studio and its page, the local channel,
the command line, the files it keeps, and the guides in `docs/` for
installing it. Out of scope: vulnerabilities in a PLC, in SQL Server or in a
dependency that DataRelay does not make reachable (report those to their
makers), and setups that the guides advise against.

How DataRelay protects what it keeps, and who may do what, is described in
[`docs/architecture.md`](docs/architecture.md) and
[`docs/access-and-audit.md`](docs/access-and-audit.md); with which
algorithms, against whom and with what limits, in
[`docs/cryptography.md`](docs/cryptography.md). Each release carries
an SBOM and a signed provenance statement for its files and its container
image; [`docs/getting-started.md`](docs/getting-started.md#checking-a-download)
says how to check them.
