import type { Database, Provider, TypedConnection } from "./databases";

// What the window holds while a connection is filled in. Both ways of entering it are
// kept, so going to the other and back loses nothing.
export type ConnectionForm = {
  provider: string;
  entry: "fields" | "value";
  server: string;
  database: string;
  withLogin: boolean;
  login: string;
  password: string;
  trustCertificate: boolean;
  value: string;
};

// The connection as kept, without the password and the string, which never come back. One
// with more than the fields show opens on the string, so nothing is lost by saving it.
export function formOf(database: Database | null, providers: Provider[]): ConnectionForm {
  const parts = database?.connection?.parts;
  const known = providers.find((each) => each.name === database?.provider) ?? providers[0];
  return {
    provider: known?.name ?? "",
    entry: database?.connection?.holdsMore ? "value" : "fields",
    server: parts?.server ?? "",
    database: parts?.database ?? "",
    withLogin: parts === undefined || parts.login !== null,
    login: parts?.login ?? "",
    password: "",
    trustCertificate: parts?.trustCertificate ?? false,
    value: "",
  };
}

// The connection to send, or null while something it needs is missing.
export function typedIn(form: ConnectionForm): TypedConnection | null {
  const { provider } = form;
  if (form.entry === "value") {
    return form.value === "" ? null : { provider, value: form.value };
  }
  const { trustCertificate } = form;
  const [server, database, login] = [form.server.trim(), form.database.trim(), form.login.trim()];
  if (server === "" || database === "" || (form.withLogin && (login === "" || form.password === ""))) {
    return null;
  }
  return form.withLogin
    ? { provider, server, database, login, password: form.password, trustCertificate }
    : { provider, server, database, login: null, password: null, trustCertificate };
}
