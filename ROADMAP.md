# Roadmap

What DataRelay is meant to do next, roughly in the order it will come. There
are no dates: each item is done when it passes the same checks as the rest.
To ask for something that is not here, open a request issue and describe the
need.

## Changes to the plant

- **Four eyes.** A change to a station goes into service only once a second
  account has approved it.
- **A station's versions.** Every version a station was applied with, and
  going back to one of them in a click.

## Compliance

- The rest of the EU Cyber Resilience Act: a declared period of security
  updates, and programs ready to install, signed.
- A table of the requirements of IEC 62443-4-2 against what DataRelay does.
- The audit log anchored: its latest hash signed from time to time with a
  key DataRelay itself cannot use, so that rewriting the chain needs more
  than the data key.
- Exporting the audit log's filtered entries as CSV.

## Running a plant

- **Metrics** for Prometheus and OpenTelemetry: run latency, errors, stations
  down.
- **Dry run.** A transaction run against a test database, or a packet from
  the audit log replayed, without touching the PLC.
- An optional request id in the answer to the PLC.
- The return value of a stored procedure read and used.
- Tests at scale, with many stations on one DataRelay.

## Accounts and keys

- Company accounts: Active Directory, LDAP, OpenID Connect.
- The data key bound to the computer's TPM on Windows, and a new data key on
  demand, with every kept file sealed again under it.
- Post-quantum cryptography beyond the studio's
  [key exchange](docs/cryptography.md#quantum-computers): a post-quantum
  certificate once browsers accept one; on OPC UA, as soon as the
  specification and the PLCs offer a policy.

## New pieces

- PostgreSQL as a database provider.
- Modbus TCP, Beckhoff (ADS) and Rockwell (EtherNet/IP) controllers and
  protocols, in the order users ask for them.

## Larger, each to be designed on its own

- **High availability:** two DataRelay, one active and one waiting to take
  its stations over.
- **A central console** for many DataRelay across plants.
- **Writes kept while the database is down**, only for transactions that do
  nothing but record. It touches how DataRelay behaves on failure, so it
  will be discussed in the open before any code.
