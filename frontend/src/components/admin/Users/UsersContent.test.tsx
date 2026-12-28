import { fireEvent, render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { useGetUsers } from '../../../hooks/admin/useGetUsers';
import { useAdminAuth } from '../../../hooks/admin/useAdminAuth';
import { UsersContent } from './UsersContent';

vi.mock('../../../hooks/admin/useGetUsers', () => ({
  useGetUsers: vi.fn(),
}));

vi.mock('../../../hooks/admin/useAdminAuth', () => ({
  useAdminAuth: vi.fn(),
}));

vi.mock('../Modals/AdminInviteModal', () => ({
  AdminInviteModal: () => null,
}));

vi.mock('../Modals/DeleteUserModal', () => ({
  DeleteUserModal: () => null,
}));

vi.mock('../../../hooks/admin/useBlockUser', () => ({
  useBlockUser: () => ({
    blockUser: vi.fn(),
    unblockUser: vi.fn(),
    loading: false,
    error: null,
  }),
}));

const userItem = {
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

describe('UsersContent background refresh', () => {
  beforeEach(() => {
    vi.mocked(useAdminAuth).mockReturnValue({
      isSuperAdmin: false,
    } as ReturnType<typeof useAdminAuth>);
  });

  it('preserves block-modal draft while the users list rerenders', async () => {
    vi.mocked(useGetUsers).mockReturnValue({
      users: [userItem],
      loading: false,
      error: null,
      fetchUsers: vi.fn(),
    });
    const { rerender } = render(<UsersContent />);
    const user = userEvent.setup();

    await user.click(screen.getByTitle('Zablokuj użytkownika'));
    await user.type(screen.getByLabelText('Powód:'), 'Security review');
    const duration = screen.getByLabelText('Czas blokady (godziny):');
    fireEvent.change(duration, { target: { value: '72' } });

    vi.mocked(useGetUsers).mockReturnValue({
      users: [{ ...userItem, firstName: 'Updated' }],
      loading: false,
      error: null,
      fetchUsers: vi.fn(),
    });
    rerender(<UsersContent />);

    expect(screen.getByLabelText('Powód:')).toHaveValue('Security review');
    expect(screen.getByLabelText('Czas blokady (godziny):')).toHaveValue(72);
  });
});
