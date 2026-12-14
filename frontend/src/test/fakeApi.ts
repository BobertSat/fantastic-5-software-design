import { vi } from 'vitest';

// A string body with headers is sent as it is (e.g. a CSV download); anything else as JSON.
type Reply = { status: number; body?: unknown; headers?: Record<string, string> };
type Route = (request: { method: string; url: string; headers: Record<string, string>; body: unknown }) => Reply;

/** Replaces fetch with a tiny router; returns the recorded requests so tests can check headers and bodies. */
export function fakeApi(routes: Record<string, Route | Reply>) {
  const calls: { method: string; url: string; headers: Record<string, string>; body: unknown }[] = [];
  vi.stubGlobal(
    'fetch',
    vi.fn(async (url: string, init: RequestInit = {}) => {
      const method = init.method ?? 'GET';
      const request = {
        method,
        url,
        headers: (init.headers ?? {}) as Record<string, string>,
        // JSON bodies are parsed; a FormData upload is kept as it is.
        body: typeof init.body === 'string' ? JSON.parse(init.body) : (init.body ?? undefined),
      };
      calls.push(request);
      const route = routes[`${method} ${url}`];
      if (!route) {
        throw new TypeError('Failed to fetch');
      }
      const reply = typeof route === 'function' ? route(request) : route;
      if (reply.headers) {
        return new Response(reply.body as string, { status: reply.status, headers: reply.headers });
      }
      return new Response(reply.body === undefined ? null : JSON.stringify(reply.body), {
        status: reply.status,
        headers: { 'Content-Type': 'application/json' },
      });
    }),
  );
  return calls;
}

export function problem(status: number, code: string, title = 'Error') {
  return { status, body: { title, status, code } };
}
