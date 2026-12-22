import type { Program } from "./model";

// Addresses neutral to any controller: the page passes them on as written.
const tagAt = (name: string) => `Linea/${name}`;

// The program drawn in docs/block-transactions.md, used by the tests as one
// example of every kind of block. Its procedure's types are a placeholder: the page passes them on as
// the provider wrote them.
export const sample: Program = {
  name: "Workability",
  start: {
    all: [
      { compare: { tag: { address: tagAt("Trigger"), type: "Int" }, is: "Equal", value: "1" } },
      {
        any: [
          { compare: { tag: { address: tagAt("Pronto"), type: "Bool" }, is: "Equal", value: "true" } },
          { not: { compare: { tag: { address: tagAt("Manuale"), type: "Bool" }, is: "Equal", value: "true" } } },
        ],
      },
    ],
  },
  variables: [{ name: "Esito", type: "Bool", initial: "false" }],
  steps: [
    {
      read: {
        name: "Dati pezzo",
        tags: [
          { as: "OrderId", address: tagAt("OrderId"), type: "DInt" },
          { as: "StationId", address: tagAt("StationId"), type: "DInt" },
        ],
      },
    },
    { read: { tags: [{ as: "Ricetta", address: tagAt("Ricetta"), type: "String", maxLength: 64 }] } },
    {
      execute: {
        procedureName: "dbo.Controlla",
        timeoutMs: 5000,
        inputs: [
          { parameter: "OrderId", type: "int", from: "OrderId" },
          { parameter: "Mode", type: "smallint", value: "2" },
        ],
        outputs: [{ parameter: "Allowed", type: "bit", to: "Allowed" }],
      },
    },
    { set: { variable: "Esito", from: "Allowed" } },
    { write: { tags: [{ address: tagAt("Allowed"), type: "Bool", from: "Esito" }] } },
    { write: { name: "Esito", tags: [{ address: tagAt("Codice"), type: "DInt", value: "7" }] } },
    {
      execute: {
        procedureName: "dbo.Registra",
        inputs: [{ parameter: "Dati", type: "provider-type", fromPacket: "Dati pezzo" }],
        outputs: [{ parameter: "Risposta", type: "provider-type", toPacket: "Risposta" }],
      },
    },
    { write: { name: "Dalla risposta", fromPacket: "Risposta", tags: [{ address: tagAt("Lotto"), type: "DInt", from: "Lotto" }] } },
  ],
  end: {
    done: { address: tagAt("Done"), type: "Bool" },
    error: { address: tagAt("Error"), type: "Bool" },
    reset: [{ address: tagAt("Trigger"), type: "Int", value: "0" }],
  },
};
