import { act, renderHook } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { API_CONFIG } from '../../config/apiConfig';
import { httpClient } from '../../services/http/HttpClient';
import { useAdminRequests } from './useAdminRequests';

vi.mock('../../services/http/HttpClient', () => ({
  httpClient: { fetch: vi.fn() },
}));

describe('useAdminRequests decision comments', () => {
  beforeEach(() => {
    vi.mocked(httpClient.fetch).mockReset();
  });

  it('sends a rejection justification and reads/writes the same comment history', async () => {
    vi.mocked(httpClient.fetch)
      .mockResolvedValueOnce({})
      .mockResolvedValueOnce([])
      .mockResolvedValueOnce({
        id: 'comment-1',
        adminRequestId: 'request-1',
        authorAdminId: 'admin-1',
        authorUserName: 'admin',
        authorDisplayName: 'Admin',
        text: 'Follow-up',
        kind: 'Discussion',
        createdAtUtc: '2026-01-01T10:00:00Z',
      });

    const { result } = renderHook(() => useAdminRequests());

    await act(async () => {
      await result.current.rejectRequest('request-1', 'A sufficiently clear reason.');
      await result.current.getComments('request-1');
      await result.current.addComment('request-1', 'Follow-up');
    });

    expect(httpClient.fetch).toHaveBeenNthCalledWith(1, {
      url: API_CONFIG.endpoints.adminRequests.reject('request-1'),
      method: 'PATCH',
      body: JSON.stringify({ reason: 'A sufficiently clear reason.' }),
    });
    expect(httpClient.fetch).toHaveBeenNthCalledWith(2, {
      url: API_CONFIG.endpoints.adminRequests.comments('request-1'),
      method: 'GET',
    });
    expect(httpClient.fetch).toHaveBeenNthCalledWith(3, {
      url: API_CONFIG.endpoints.adminRequests.addComment('request-1'),
      method: 'POST',
      body: JSON.stringify({ text: 'Follow-up' }),
    });
  });
});
