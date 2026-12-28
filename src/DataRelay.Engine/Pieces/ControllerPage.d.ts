// What a controller runs in the page, the script IController.OpenPage gives:
// what only the controller knows of its addresses and of the files its own
// tool writes, so the page never names a kind of PLC. The script is a module
// whose default export is a ControllerPage; it holds no text a person reads,
// which stays in the page, translated.

// A tag a file gives, with the address the controller writes and one of the
// types the catalog lists for it; elements for an array one tag holds.
export type ImportedRow = {
  name: string;
  address: string;
  type: string;
  maxLength: number | null;
  elements?: number;
};

export type ImportOptions = {
  // A table that writes leaves out what the PLC lets only be read.
  writing: boolean;
  // The most rows to give: what the transaction can still take.
  limit: number;
  // The most elements of an array the station's protocol carries, null when
  // none is known: an array is then one row per element.
  mostElements: number | null;
};

// The rows, and what was left out and why, counted for the page to say.
export type ImportedRows = {
  rows: ImportedRow[];
  // Members the PLC keeps from any client.
  hidden: number;
  // Members the PLC lets only be read, left out of a table that writes.
  readOnly: number;
  // Types DataRelay cannot pass, by the file's names.
  unknownTypes: string[];
  // Types of the file's project it does not define.
  missingTypes: string[];
  // Whether the limit stopped the walk.
  cut: boolean;
};

// A file read whole: its parts, such as the PLC's blocks, each giving rows.
// Going through them may still fail, on a file nested past what the script goes
// into.
export type ImportFile = {
  parts: string[];
  rows: (parts: readonly string[], options: ImportOptions) => ImportedRows;
};

// Where a file stops being what the controller reads, as the number of its
// line, counted from 1. Nothing is taken from such a file: half of it would
// look like all of it.
export type Unreadable = { unreadableAt: number };

export type ControllerImport = {
  // The file input's accept attribute.
  accept: string;
  // The file as a text, with the names of the types the catalog lists for
  // the controller.
  read: (text: string, types: readonly string[]) => ImportFile | Unreadable;
};

export type ControllerPage = {
  // The last member of a tag's address, as a datum or a packet's key would
  // be named after it; null for no member.
  lastMember: (address: string) => string | null;
  // Tags taken from a file of the controller's tool, or null for none.
  import: ControllerImport | null;
};
