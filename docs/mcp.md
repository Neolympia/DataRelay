# Connecting an AI through MCP

DataRelay serves an MCP server (Model Context Protocol, the protocol an AI
assistant uses to call tools) at `/mcp`, beside the studio: on this computer at
`http://localhost:5100/mcp`, and from the network at `https://<host>:5443/mcp`
once the studio is opened to it. An AI's client connected there can do what a
person with the same role and permissions can do in the studio, no more and no
less: each tool does the work of one of the studio's routes and asks for the
same capability.

This guide is for whoever connects an assistant (Claude Code, Claude
Desktop or any other MCP client) to a DataRelay installation.

## What the AI gets

- **One account, one key.** `/mcp` opens only with an API key of a service
  account, sent as `Authorization: Bearer drk_…`. A person's signed-in
  session never opens it: a browser never adds that header by itself, so a
  hostile page open beside the studio cannot act through it.
- **What the account may do, and nothing else.** The client is listed only the
  tools the account's role and permissions reach; a call to any other is refused
  as the route would refuse it.
- **No secret passes through the AI.** What would take a password, a
  connection string or a file answers with a link to the section of the
  studio where a person does it, signed in with their own account: adding a
  person's account, setting somebody's password, setting a credential,
  exporting or importing a snapshot, turning the key
  passwords on or off. The one exception is a service account's new API key:
  the tool that makes it returns it, once, in the conversation. A client that supports URL elicitation asks its
  person to open the link; one that does not shows it in the tool's
  message. A client running unattended may drop it, and then the person
  goes to that section of the studio directly. The audit log records the
  person, not the AI.
- **Everything else is a tool**: the state, the search of devices, the stations
  (read, create, save, compare, apply, retry, take offline, delete) and their
  versions (listed, read, compared, gone back to), whether four eyes are on, the
  PLCs' tags, the lengths of their texts and their certificates, the procedures'
  signatures, the credentials (listed and removed), the accounts and their keys,
  whether a snapshot or the key passwords are in place, and a new key copy due, cancelling a
  snapshot waiting for the next start, the audit log and where it is copied, the
  process logs with their aliases resolved.

No tool approves a station: with [four eyes](studio.md#four-eyes) on, a change
an AI saves goes online only once a person has approved it. No tool turns them
on or off either: that is an owner's.

No tool signs in or out, changes one's own password, recovers an owner's,
sets the page's language or makes the first account: these are a person's.
Unlocking the data key and starting over happen before the studio serves
anything, on the page or at the terminal, so no AI is connected yet.

## Setting it up

1. To reach DataRelay from another computer, open the studio to the network
   (`DATARELAY_LISTEN`, see [on the network](running.md#on-the-network)). Without a
   certificate of the company's (`DATARELAY_HTTPS_CERT`), DataRelay's own is
   self-signed, and the AI's client must be made to trust it, or refuses
   to connect.
2. In the studio, as an administrator, open **Users** and add a **Service
   account** with the role the AI needs (see below). It starts as Observer,
   which only reads. A service account that is an Administrator or an Auditor
   takes an owner to add.
3. On that account, under **API keys**, create a **New API key** and say what it is
   for. Copy it (`drk_…`): it is shown once.
4. Give the key to the AI's client. For Claude Code:

   ```bash
   claude mcp add --transport http datarelay https://datarelay.example:5443/mcp \
     --header "Authorization: Bearer drk_…"
   ```

5. Check it: ask the AI which of DataRelay's tools it has. The list follows the
   account's role and permissions; an empty one, or a refusal with 401, means
   the key is wrong or revoked.

To cut the AI off, revoke the key or remove the account; nothing else needs
to change.

## Which role

Give the lowest role that does the job, as for a person. Each role but the
Auditor holds what the ones above it in this table do.

| Role | What the AI can then do |
| --- | --- |
| Observer | Read the state, the stations and their versions; change nothing |
| Operator | Also have a running station that waits for its PLC try again now |
| Maintenance technician (`Maintainer`) | Also trust, distrust or discard PLC certificates, and see when the last snapshot was made (a person takes one on the page) |
| Integrator | Also search the networks for devices (start, read, stop), browse the PLCs, find a text's length, create, edit, apply (with four eyes on, once a person has approved), take offline and delete stations, go back to a version, list, check and remove credentials (a credential's value is typed on the page) |
| Administrator | Also list the accounts and, for those below its own, set role and permissions, remove them, add service accounts, create and revoke their keys; read and verify the audit log, see where it is copied; resolve aliases in the process logs; see whether the key passwords are in place, and cancel a waiting snapshot (restoring a snapshot and the key passwords themselves are done on the page) |
| Auditor | Read and verify the audit log, see where it is copied, resolve aliases in the process logs; nothing of the plant |

A service account is never an owner, so no AI manages administrators, makes
the key copy or decides where the audit log is copied. A
[permission](access-and-audit.md#roles-and-permissions) on top of the role
gives one power without the rest of a higher role: resolving aliases to an
Observer, say.

From Maintenance technician up the AI can trust a PLC's certificate. Trusting
one means comparing its fingerprint with the one the PLC itself shows, which
an AI has no way to do: give it such a role only where a person makes that
comparison.

Give Administrator only to an AI meant to manage accounts: it holds everything
an Integrator does too.

An AI saves a station with the stamp of the file it read: when somebody has
changed the file since, the save is refused and the AI reads the station again,
as a person does on the page. It applies one with the stamp of the comparison
it looked at, for the same reason.

## What the audit log shows

Every change made through MCP is recorded like any other, with the
service account's name, the key's id and **via MCP**, so a reader tells it
apart from the same key used on the HTTP API.

Applying, deleting and taking a station offline are refused without a
reason, as on the page: the tools take it in `reason`, at most 1000
characters, and the log keeps it. Tell the AI to give one. Trusting,
distrusting or discarding a PLC certificate takes one too, if given.
