import { act, renderHook, waitFor } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { httpClient } from '../../services/http/HttpClient';
import { useAdminAuth } from './useAdminAuth';
import { useGetUsers, type UserListItem } from './useGetUsers';

vi.mock('../../services/http/HttpClient', () => ({
  httpClient: { fetch: vi.fn() },
}));
vi.mock('./useAdminAuth', () => ({
  useAdminAuth: vi.fn(),
}));

const userItem: UserListItem = {
  id: 'user-id',
  userName: 'trader',
  email: 'trader@example.test',
  firstName: 'Test',
  lastName: 'User',
  role: 'User',
  status: 'Active',
  createdAtUtc: '2026-01-01T00:00:00Z',
  isBlocked: false,
  blockedUntilUtc: null,
};

describe('useGetUsers background refresh', () => {
  beforeEach(() => {
    vi.mocked(useAdminAuth).mockReturnValue({
      token: 'admin-token',
      sessionId: null,
      adminId: null,
      username: 'admin',
      email: null,
      isSuperAdmin: true,
      isTempToken: false,
      requiresTwoFactor: false,
      isAuthenticated: true,
      setSession: vi.fn(),
      clearSession: vi.fn(),
      logout: vi.fn(),
      isTokenExpired: () => false,
      getTokenExpiry: () => null,
      STORAGE_KEY: 'test-admin-session',
    });
  });

  it('keeps existing users visible while a background request is pending', async () => {
    let resolveRefresh!: (users: UserListItem[]) => void;
    const refreshResult = new Promise<UserListItem[]>((resolve) => {
      resolveRefresh = resolve;
    });
    vi.mocked(httpClient.fetch)
      .mockResolvedValueOnce([userItem])
      .mockReturnValueOnce(refreshResult);

    const { result } = renderHook(() => useGetUsers());
    await waitFor(() => {
      expect(result.current.loading).toBe(false);
      expect(result.current.users).toEqual([userItem]);
    });

    let refreshPromise = Promise.resolve();
    act(() => {
      refreshPromise = result.current.fetchUsers();
    });

    expect(result.current.loading).toBe(false);
    expect(result.current.users).toEqual([userItem]);

    await act(async () => {
      resolveRefresh([userItem]);
      await refreshPromise;
    });
    expect(result.current.loading).toBe(false);
  });
});
