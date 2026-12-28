import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { httpClient } from './HttpClient';

describe('HttpClient authentication token selection', () => {
  let authorizationHeader: string | null;

  beforeEach(() => {
    localStorage.clear();
    authorizationHeader = null;
    vi.stubGlobal('fetch', vi.fn(async (_input: RequestInfo | URL, init?: RequestInit) => {
      authorizationHeader = new Headers(init?.headers).get('Authorization');
      return new Response('{}', {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      });
    }));
  });

  afterEach(() => {
    localStorage.clear();
    vi.unstubAllGlobals();
  });

  it('uses the user token for user endpoints when both sessions exist', async () => {
    localStorage.setItem('auth_token', 'user-token');
    localStorage.setItem('trading-admin-session', JSON.stringify({
      token: 'admin-token',
      isTempToken: false,
    }));

    await httpClient.fetch({ url: '/user/2fa-status', method: 'GET' });

    expect(authorizationHeader).toBe('Bearer user-token');
  });

  it('continues to use the admin token for admin endpoints', async () => {
    localStorage.setItem('auth_token', 'user-token');
    localStorage.setItem('trading-admin-session', JSON.stringify({
      token: 'admin-token',
      isTempToken: false,
    }));

    await httpClient.fetch({ url: '/auth/admin/2fa-status', method: 'GET' });

    expect(authorizationHeader).toBe('Bearer admin-token');
  });
});
