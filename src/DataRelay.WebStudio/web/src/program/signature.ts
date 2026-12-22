import type { Outcome } from "../access";
import { sourceLinked, targetLinked } from "./edit";
import type { ProcedureInput, ProcedureOutput, Step } from "./model";

export type Execute = Extract<Step, { execute: unknown }>["execute"];

// A parameter as the server reads it from the station's database: the type
// in the file's spelling, and whether the engine can pass it at all.
export type SignatureParameter = { name: string; type: string; supported: boolean; output: boolean };

export type Signature = { parameters: SignatureParameter[] };

// Asks the server what a procedure declares, on the station being edited.
export type ReadSignature = (procedure: string) => Promise<Outcome<Signature>>;

export type Filled = {
  execute: Execute;
  // The parameters, as the block wrote them, whose datum, value or target
  // the fill drops: the page asks before it does.
  lost: string[];
  unsupported: SignatureParameter[];
};

// An execute block's parameters as the procedure declares them, in its order
// and spelling. A parameter the block already has, by name whatever the
// case, keeps what it was linked to and takes type and direction from the
// procedure; one that changes direction starts empty on the other side,
// since a source does not become a target; a new one starts empty; one the
// procedure no longer has goes. Names match regardless of case, as the
// server's check does.
export function withSignature(execute: Execute, signature: SignatureParameter[]): Filled {
  const inputs = new Map<string, ProcedureInput>();
  const outputs = new Map<string, ProcedureOutput>();
  for (const input of execute.inputs ?? []) {
    keepFirst(inputs, input.parameter, input);
  }
  for (const output of execute.outputs ?? []) {
    keepFirst(outputs, output.parameter, output);
  }

  const kept = new Set<object>();
  const nextInputs: ProcedureInput[] = [];
  const nextOutputs: ProcedureOutput[] = [];
  for (const parameter of signature) {
    const key = parameter.name.toLowerCase();
    if (parameter.output) {
      const before = outputs.get(key);
      if (before) {
        kept.add(before);
      }
      nextOutputs.push({ ...(before ?? { to: "" }), parameter: parameter.name, type: parameter.type });
    } else {
      const before = inputs.get(key);
      if (before) {
        kept.add(before);
      }
      nextInputs.push({ ...(before ?? { from: "" }), parameter: parameter.name, type: parameter.type });
    }
  }

  const lost = [
    ...(execute.inputs ?? []).filter((input) => !kept.has(input) && sourceLinked(input)),
    ...(execute.outputs ?? []).filter((output) => !kept.has(output) && targetLinked(output)),
  ].map((row) => row.parameter ?? "");

  return {
    execute: { ...execute, inputs: nextInputs, outputs: nextOutputs },
    lost,
    unsupported: signature.filter((parameter) => !parameter.supported),
  };
}

function keepFirst<T>(rows: Map<string, T>, name: string | undefined, row: T) {
  const key = (name ?? "").toLowerCase();
  if (key !== "" && !rows.has(key)) {
    rows.set(key, row);
  }
}
