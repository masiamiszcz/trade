import { act, renderHook } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { API_CONFIG } from '../../config/apiConfig';
import { ApiError } from '../../services/http/ApiError';
import { httpClient } from '../../services/http/HttpClient';
import { useAdminInvite } from './useAdminInvite';

vi.mock('../../services/http/HttpClient', () => ({
  httpClient: { fetch: vi.fn() },
}));

vi.mock('./useAdminAuth', () => ({
  useAdminAuth: () => ({ token: 'admin-session-token' }),
}));

describe('useAdminInvite', () => {
  beforeEach(() => {
    vi.mocked(httpClient.fetch).mockReset();
  });

  it('enables resend only for the active-invitation conflict response', async () => {
    vi.mocked(httpClient.fetch)
      .mockRejectedValueOnce(new ApiError(
        'Dla tego adresu istnieje już aktywne zaproszenie.',
        409,
        'request-id',
        { errorCode: 'ACTIVE_INVITATION_EXISTS' }
      ))
      .mockResolvedValueOnce({
        email: 'admin@example.com',
        expiresAt: '2026-12-29T12:00:00Z',
        message: 'Nowe zaproszenie zostało wysłane.',
      });

    const { result } = renderHook(() => useAdminInvite());

    await act(async () => {
      await result.current.inviteAdmin('admin@example.com', 'Alex', 'Admin');
    });

    expect(result.current.canResend).toBe(true);
    await act(async () => {
      await result.current.inviteAdmin('admin@example.com', 'Alex', 'Admin', true);
    });

    expect(httpClient.fetch).toHaveBeenLastCalledWith({
      url: API_CONFIG.endpoints.adminAuth.invite,
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({
        email: 'admin@example.com',
        firstName: 'Alex',
        lastName: 'Admin',
        resendExisting: true,
      }),
    });
    expect(result.current.canResend).toBe(false);
  });
});
