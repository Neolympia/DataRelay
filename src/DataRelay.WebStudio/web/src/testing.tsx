import { render } from "@testing-library/react";
import type { ReactNode } from "react";
import { vi } from "vitest";
import { I18nProvider } from "./i18n";

// A component as the page shows it, with its texts in English, the language
// jsdom's browser asks for.
export function show(ui: ReactNode) {
  return render(<I18nProvider>{ui}</I18nProvider>);
}

type Answer = () => Response | Promise<Response>;

// The studio as a component's requests meet it, one answer per method and
// path; a request it has no answer for, or whose answer throws, meets a
// studio that does not answer.
export function serve(routes: Record<string, Answer>) {
  const fetch = vi.fn<typeof globalThis.fetch>((input, init) => {
    const route = `${init?.method ?? "GET"} ${typeof input === "string" ? input : input instanceof URL ? input.href : input.url}`;
    const answer = routes[route];
    return answer ? new Promise<Response>((resolve) => resolve(answer())) : Promise.reject(new TypeError(`Failed to fetch ${route}`));
  });
  vi.stubGlobal("fetch", fetch);
  return fetch;
}

export function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status });
}
