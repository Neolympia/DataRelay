import { read, send } from "../access";

// FourEyesView on the server: whether a saved file needs a second person before it is
// applied, and how many people can be that person.
export type FourEyesView = { on: boolean; approvers: number };

export function readFourEyes() {
  return read<FourEyesView>("/api/four-eyes");
}

export function setFourEyes(on: boolean) {
  return send<FourEyesView>(on ? "/api/four-eyes/on" : "/api/four-eyes/off");
}
