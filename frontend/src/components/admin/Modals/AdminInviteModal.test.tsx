import { fireEvent, render, screen } from '@testing-library/react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { AdminInviteModal } from './AdminInviteModal';

const { inviteAdminMock, inviteHookState } = vi.hoisted(() => ({
  inviteAdminMock: vi.fn(),
  inviteHookState: {
    loading: false,
    error: null as string | null,
    successMessage: null as string | null,
    canResend: false,
  },
}));

vi.mock('../../../hooks/admin/useAdminInvite', () => ({
  useAdminInvite: () => ({ inviteAdmin: inviteAdminMock, ...inviteHookState }),
}));

describe('AdminInviteModal', () => {
  beforeEach(() => {
    inviteAdminMock.mockReset();
    Object.assign(inviteHookState, {
      loading: false,
      error: null,
      successMessage: null,
      canResend: false,
    });
  });

  it('shows email delivery status without displaying or copying an invitation token', async () => {
    inviteAdminMock.mockResolvedValue({
      email: 'new-admin@example.com',
      expiresAt: '2026-12-29T12:00:00Z',
      message: 'Wiadomość z zaproszeniem została przekazana do serwera pocztowego.',
    });

    render(<AdminInviteModal isOpen onClose={vi.fn()} />);

    fireEvent.change(screen.getByLabelText('Email:'), {
      target: { value: 'new-admin@example.com' },
    });
    fireEvent.change(screen.getByLabelText('Imię:'), {
      target: { value: 'Alex' },
    });
    fireEvent.change(screen.getByLabelText('Nazwisko:'), {
      target: { value: 'Admin' },
    });
    fireEvent.click(screen.getByRole('button', { name: '✉️ Wyślij zaproszenie' }));

    expect(await screen.findByText('✅ Zaproszenie przekazano do serwera pocztowego')).toBeInTheDocument();
    expect(screen.getByText('new-admin@example.com')).toBeInTheDocument();
    expect(screen.queryByRole('textbox')).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /Kopiuj Link/i })).not.toBeInTheDocument();
    expect(document.body.textContent).not.toContain('invitationToken');
  });

  it('offers an explicit replacement after an active-invitation conflict', async () => {
    inviteHookState.error = 'Dla tego adresu istnieje już aktywne zaproszenie.';
    inviteHookState.canResend = true;
    inviteAdminMock.mockResolvedValue({
      email: 'new-admin@example.com',
      expiresAt: '2026-12-29T12:00:00Z',
      message: 'Nowe zaproszenie przekazano do serwera pocztowego, a poprzednie unieważniono.',
    });

    render(<AdminInviteModal isOpen onClose={vi.fn()} />);

    fireEvent.change(screen.getByLabelText('Email:'), {
      target: { value: 'new-admin@example.com' },
    });
    fireEvent.change(screen.getByLabelText('Imię:'), {
      target: { value: 'Alex' },
    });
    fireEvent.change(screen.getByLabelText('Nazwisko:'), {
      target: { value: 'Admin' },
    });
    fireEvent.click(screen.getByRole('button', { name: '✉️ Wyślij nowe zaproszenie' }));

    expect(await screen.findByText('✅ Zaproszenie przekazano do serwera pocztowego')).toBeInTheDocument();
    expect(screen.getByText('Nowe zaproszenie przekazano do serwera pocztowego, a poprzednie unieważniono.')).toBeInTheDocument();
    expect(inviteAdminMock).toHaveBeenCalledWith(
      'new-admin@example.com',
      'Alex',
      'Admin',
      true
    );
  });
});
