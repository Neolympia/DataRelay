# The engine's runtime

The most delicate part: concurrency, shutdown and changes applied while
running. Read the comments at the points below, and the rule above each of
their tests, before touching it.

- `StationSupervisor` → `StationRunner` → `ProgramRunner` (one block
  program, `src/DataRelay.Engine/Programs`). Changes to the stations go
  through one at a time (`_changes`), and each station has its own stop
  token, never the one of whoever asks for the change.
- **Stopping does not cancel**: `ProgramRunner.DisposeAsync` waits for the
  run under way. **Being superseded does not interrupt the database**: the
  EXECUTE block uses `CancellationToken.None` and listens only to its own
  timeout. Both are protected by tests: do not "simplify" them.
- The revision per transaction depends on equality by content of
  `TransactionProgram` (and of the `Equals` of conditions, blocks and end): a
  new field holding a list has to be compared there too
  (`TransactionProgramEqualityTests`).
- A change here is tried by running the tests several times (they are
  concurrent: a defect can show once in ten runs) and, where possible, on the
  full bench described in the root `AGENTS.md`.
