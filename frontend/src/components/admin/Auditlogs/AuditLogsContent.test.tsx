import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { useAuditLogs } from '../../../hooks/admin/useAuditLogs';
import { UnifiedAuditLog } from '../../../types/admin';
import { AuditLogsContent } from './AuditLogsContent';

vi.mock('../../../hooks/admin/useAuditLogs', () => ({
  useAuditLogs: vi.fn(),
}));

const auditLog: UnifiedAuditLog = {
  id: 'log-1',
  category: 'User',
  action: 'CryptoPurchase',
  actorId: 'user-1',
  actorName: 'trader',
  actorRole: 'User',
  outcome: 'Succeeded',
  targetType: 'CryptoTransaction',
  targetId: 'transaction-1',
  processId: 'process-1',
  requestId: null,
  errorCode: null,
  createdAtUtc: '2026-01-15T12:30:00Z',
  ipAddress: null,
  userAgent: null,
  details: '{"symbol":"BTCUSDT","quantity":0.5}',
};

const setPage = vi.fn();
const setPageSize = vi.fn();
const refresh = vi.fn();

describe('AuditLogsContent', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.mocked(useAuditLogs).mockReturnValue({
      logs: [auditLog],
      totalCount: 27,
      currentPage: 2,
      totalPages: 3,
      loading: false,
      error: null,
      pageSize: 25,
      setPage,
      setPageSize,
      refresh,
    });
  });

  it('shows audit rows and opens readable entry details', async () => {
    const user = userEvent.setup();
    render(<AuditLogsContent />);

    expect(screen.getByText('CryptoPurchase')).toBeInTheDocument();
    expect(screen.getByText('27 wpisów · strona 2 z 3')).toBeInTheDocument();
    await user.click(screen.getByText('CryptoPurchase'));

    const dialog = screen.getByRole('dialog');
    expect(dialog).toHaveTextContent('Szczegóły wpisu');
    expect(dialog).toHaveTextContent('CryptoTransaction');
    expect(dialog).toHaveTextContent('"symbol": "BTCUSDT"');
    expect(dialog).toHaveTextContent('"quantity": 0.5');
  });

  it('resets to the first page when filters change and clamps next-page navigation', async () => {
    const user = userEvent.setup();
    render(<AuditLogsContent />);

    await user.type(screen.getByLabelText('Wyszukaj'), 'CfdPosition');
    expect(setPage).toHaveBeenLastCalledWith(1);
    expect(vi.mocked(useAuditLogs).mock.lastCall?.[0].search).toBe('CfdPosition');

    await user.click(screen.getByRole('button', { name: 'Następna' }));
    const pageUpdater = setPage.mock.lastCall?.[0] as (page: number) => number;
    expect(pageUpdater(2)).toBe(3);
  });

  it('renders the empty result state', () => {
    vi.mocked(useAuditLogs).mockReturnValue({
      logs: [],
      totalCount: 0,
      currentPage: 1,
      totalPages: 1,
      loading: false,
      error: null,
      pageSize: 25,
      setPage,
      setPageSize,
      refresh,
    });

    render(<AuditLogsContent />);

    expect(screen.getByText('Brak wpisów spełniających kryteria.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Poprzednia' })).toBeDisabled();
    expect(screen.getByRole('button', { name: 'Następna' })).toBeDisabled();
  });
});
