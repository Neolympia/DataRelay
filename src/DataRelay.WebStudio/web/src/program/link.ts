import { tagOf } from "../transactions";
import { sourceLinked, targetLinked, withSource, withTarget } from "./edit";
import type { Program, Step } from "./model";
import type { ControllerPage } from "../../../../DataRelay.Engine/Pieces/ControllerPage";
import type { Execute } from "./signature";

export type Write = Extract<Step, { write: unknown }>["write"];

type Datum = { name: string; variable: boolean };

// What the blocks above a step have given a value to, as the engine's
// DataScope sees it: the local variables, wherever they are declared, then
// what each read and each procedure above names. Keys are in lower case,
// since the engine matches names whatever the case. A packet's keys are
// null when a procedure fills it, known only as the run goes.
export type Above = { data: Map<string, Datum>; packets: Map<string, string[] | null> };

export function dataAbove(program: Program, index: number): Above {
  const data = new Map<string, Datum>();
  const packets = new Map<string, string[] | null>();
  // The first one named keeps the name: the engine refuses a second one,
  // and says so under its block.
  const datum = (name: string | undefined, variable: boolean) => {
    const trimmed = name?.trim() ?? "";
    if (trimmed !== "" && !data.has(key(trimmed))) {
      data.set(key(trimmed), { name: trimmed, variable });
    }
  };
  const packet = (name: string | undefined, keys: string[] | null) => {
    if (key(name) !== "" && !packets.has(key(name))) {
      packets.set(key(name), keys);
    }
  };

  for (const variable of program.variables ?? []) {
    datum(variable.name, true);
  }
  for (const step of (program.steps ?? []).slice(0, index)) {
    if ("read" in step && step.read) {
      const names = (step.read.tags ?? []).map((tag) => tag.as?.trim() ?? "").filter((name) => name !== "");
      names.forEach((name) => datum(name, false));
      packet(step.read.name, names);
    } else if ("execute" in step && step.execute) {
      for (const output of step.execute.outputs ?? []) {
        datum(output.to, false);
        packet(output.toPacket, null);
      }
    }
  }
  return { data, packets };
}

export type Linked<T> = {
  block: T;
  // The rows, by parameter or tag, whose link the button replaces with
  // another: the page asks before it does.
  changed: string[];
  linked: number;
  toLink: number;
  // The packet the block writes from when a procedure fills it: its keys
  // are known only as the run goes, so nothing is linked.
  unknownKeys: string | null;
};

// Every input takes the datum named as its parameter, every output gives
// its value to a datum of its parameter's name: a new one, or the variable
// so named. A row already linked to something else is linked again, once
// the page has asked; one with no datum of its name keeps what it had. A
// row that moves a whole packet keeps it, since a JSON object is not one
// datum; so does an output whose name a read or a procedure above already
// took, as the engine would refuse the link.
export function executeByName(execute: Execute, above: Above): Linked<Execute> {
  const changed: string[] = [];
  const inputs = (execute.inputs ?? []).map((input) => {
    const datum = above.data.get(key(input.parameter));
    if (datum === undefined || input.fromPacket !== undefined || same(input.from, datum.name)) {
      return input;
    }
    note(changed, sourceLinked(input), input.parameter);
    return withSource(input, "from", datum.name);
  });
  const outputs = (execute.outputs ?? []).map((output) => {
    const name = output.parameter?.trim() ?? "";
    const datum = above.data.get(name.toLowerCase());
    if (name === "" || output.toPacket !== undefined || datum?.variable === false || same(output.to, datum?.name ?? name)) {
      return output;
    }
    note(changed, targetLinked(output), output.parameter);
    return withTarget(output, "to", datum?.name ?? name);
  });
  const linked = inputs.filter(sourceLinked).length + outputs.filter(targetLinked).length;
  return { block: { ...execute, inputs, outputs }, changed, linked, toLink: inputs.length + outputs.length - linked, unknownKeys: null };
}

// Every tag takes the datum named as the last member of its address, which
// the station's controller reads: DB_Out.Lot takes Lot. Writing from a
// packet, the tag takes the key so named.
export function writeByName(write: Write, above: Above, lastMember: ControllerPage["lastMember"]): Linked<Write> {
  const packetName = write.fromPacket?.trim() ?? "";
  const fromPacket = packetName !== "";
  const packet = fromPacket ? above.packets.get(key(packetName)) : undefined;
  const names = new Map<string, string>();
  if (!fromPacket) {
    above.data.forEach((datum, name) => names.set(name, datum.name));
  }
  // The first spelling of a key is the one the engine keeps.
  for (const name of fromPacket ? (packet ?? []) : []) {
    if (!names.has(key(name))) {
      names.set(key(name), name);
    }
  }
  const changed: string[] = [];
  const tags = (write.tags ?? []).map((tag) => {
    const address = tagOf(tag.address);
    const name = address === null ? undefined : names.get(key(lastMember(address) ?? ""));
    if (name === undefined || same(tag.from, name)) {
      return tag;
    }
    note(changed, sourceLinked(tag), tagOf(tag.address) ?? "");
    return withSource(tag, "from", name);
  });
  const linked = tags.filter(sourceLinked).length;
  return { block: { ...write, tags }, changed, linked, toLink: tags.length - linked, unknownKeys: packet === null ? packetName : null };
}

function key(name: string | undefined): string {
  return name?.trim().toLowerCase() ?? "";
}

function same(written: string | undefined, name: string): boolean {
  return written?.trim().toLowerCase() === name.toLowerCase();
}

function note(changed: string[], wasLinked: boolean, name: string | undefined) {
  if (wasLinked) {
    changed.push(name ?? "");
  }
}
