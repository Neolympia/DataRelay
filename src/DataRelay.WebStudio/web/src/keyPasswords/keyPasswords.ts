import { read } from "../access";

// KeyPasswordsStatus on the server: whether the data key is under the
// administrators' passwords, and whether this request comes from the computer DataRelay runs on, the
// only place either change is made.
export type KeyPasswordsStatus = {
  on: boolean;
  changeableHere: boolean;
};

export function readKeyPasswords(): Promise<KeyPasswordsStatus | null> {
  return read<KeyPasswordsStatus>("/api/key-passwords");
}
