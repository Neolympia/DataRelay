import { describe, expect, it } from "vitest";
import { base64, downloadName } from "./keyCopy";

describe("downloadName", () => {
  // The file is saved under the name the server gave: the encoded form when
  // there is one, else the plain one with or without quotes, else a name of
  // our own. Risk: a copy saved as "export" with no hint of the computer or
  // day it belongs to, or under a name cut at its first space.
  it("takes the server's name, encoded first", () => {
    expect(downloadName("attachment; filename=DataRelay-PC.drkey; filename*=UTF-8''DataRelay-P%C3%84-2026-11-02.drkey")).toBe("DataRelay-PÄ-2026-11-02.drkey");
    expect(downloadName("attachment; filename=DataRelay-LINE3-2026-11-02.drkey")).toBe("DataRelay-LINE3-2026-11-02.drkey");
    expect(downloadName('attachment; filename="DataRelay LINE3.drkey"')).toBe("DataRelay LINE3.drkey");
    expect(downloadName(null)).toBe("DataRelay.drkey");
  });
});

describe("base64", () => {
  // Every byte value comes out as the standard base64 the server decodes.
  // Risk: a file whose high bytes are mangled on the way, refused as damaged
  // although it is whole.
  it("encodes every byte value as the server reads it", () => {
    const bytes = Uint8Array.from({ length: 256 }, (_, i) => i);
    expect(Uint8Array.from(atob(base64(bytes)), (c) => c.charCodeAt(0))).toEqual(bytes);
    expect(base64(Uint8Array.from([0, 1, 2, 253, 254, 255]))).toBe("AAEC/f7/");
    expect(base64(new Uint8Array())).toBe("");
  });
});
