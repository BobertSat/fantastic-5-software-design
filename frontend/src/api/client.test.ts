import { afterEach, describe, expect, it, vi } from 'vitest';
import { ApiError, apiRequest, configureClient } from './client';

afterEach(() => {
  vi.unstubAllGlobals();
  configureClient(() => null, () => {});
});

describe('apiRequest', () => {
  it('returns nothing for 204', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response(null, { status: 204 })));
    await expect(apiRequest('DELETE', '/api/x')).resolves.toBeUndefined();
  });

  it('copes with an error that has no JSON body', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response('oops', { status: 500 })));
    await expect(apiRequest('GET', '/api/x')).rejects.toEqual(new ApiError(500, undefined, 'Request failed (500).'));
  });

  it('does not sign out on a 401 when nobody was signed in', async () => {
    const unauthorized = vi.fn();
    configureClient(() => null, unauthorized);
    vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify({ code: 'INVALID_CREDENTIALS' }), { status: 401 })));
    await expect(apiRequest('POST', '/api/auth/login', {})).rejects.toBeInstanceOf(ApiError);
    expect(unauthorized).not.toHaveBeenCalled();
  });

  it('uses the detail when there are no field errors', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify({ title: 'T', detail: 'D', errors: {} }), { status: 422 })));
    await expect(apiRequest('GET', '/api/x')).rejects.toThrow('D');
  });

  it('sends FormData as it is, so the browser sets the multipart Content-Type', async () => {
    const fetch = vi.fn(async (_url: string, _init: RequestInit) => new Response('{}', { status: 201 }));
    vi.stubGlobal('fetch', fetch);
    const form = new FormData();
    form.append('kind', 'IdentityDocument');
    await apiRequest('POST', '/api/x', form);
    const init = fetch.mock.calls[0][1];
    expect(init.body).toBe(form);
    expect(init.headers).not.toHaveProperty('Content-Type');
  });
});

