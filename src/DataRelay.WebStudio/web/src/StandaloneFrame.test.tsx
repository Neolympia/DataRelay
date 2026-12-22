import { expect, it } from "vitest";
import { Path } from "./StandaloneFrame";
import { show } from "./testing";

// Rule: a path shown on its own line may wrap only after a separator, and the
// text it holds, read or copied, is the path unchanged. Risk: a key file's
// name split in the middle on a phone, or a path copied with a character the
// file system does not have.
it("wraps a path after its separators and keeps it whole", () => {
  const path = "C:\\ProgramData\\DataRelay/secrets/data.key";
  const { container } = show(<Path>{path}</Path>);
  expect(container.textContent).toBe(path);
  expect(container.querySelectorAll("wbr")).toHaveLength(4);
});
