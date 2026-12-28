import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { useAdminAuth } from '../hooks/admin/useAdminAuth';
import { authService } from '../services/AuthenticationService';
import { AdminRegisterViaInvitePage } from './AdminRegisterViaInvitePage';

const { navigate, setSession } = vi.hoisted(() => ({
  navigate: vi.fn(),
  setSession: vi.fn(),
}));

vi.mock('react-router-dom', async (importOriginal) => {
  const actual = await importOriginal<typeof import('react-router-dom')>();
  return {
    ...actual,
    useNavigate: () => navigate,
  };
});

vi.mock('../hooks/admin/useAdminAuth', () => ({
  useAdminAuth: vi.fn(),
}));

vi.mock('../services/AuthenticationService', () => ({
  authService: { adminRegisterViaInvite: vi.fn() },
}));

describe('AdminRegisterViaInvitePage', () => {
  beforeEach(() => {
    navigate.mockReset();
    setSession.mockReset();
    vi.mocked(useAdminAuth).mockReturnValue({ setSession } as ReturnType<typeof useAdminAuth>);
    vi.mocked(authService.adminRegisterViaInvite).mockResolvedValue({
      token: 'temporary-admin-token',
      sessionId: 'registration-session',
      requiresTwoFactorSetup: true,
      message: 'Continue to two-factor setup',
    });
  });

  it('stores the temporary registration session and navigates to 2FA setup', async () => {
    const user = userEvent.setup();
    render(
      <MemoryRouter initialEntries={['/admin/register?token=invitation-token']}>
        <AdminRegisterViaInvitePage />
      </MemoryRouter>,
    );

    await user.type(screen.getByLabelText('Nazwa użytkownika'), 'new_admin');
    await user.type(screen.getByLabelText('Hasło'), 'Secure1!');
    await user.type(screen.getByLabelText('Potwierdź hasło'), 'Secure1!');
    await user.click(screen.getByRole('button', { name: 'Zarejestruj się' }));

    await waitFor(() => {
      expect(authService.adminRegisterViaInvite).toHaveBeenCalledWith({
        token: 'invitation-token',
        username: 'new_admin',
        password: 'Secure1!',
      });
    });
    expect(setSession).toHaveBeenCalledWith({
      token: 'temporary-admin-token',
      sessionId: 'registration-session',
      username: 'new_admin',
      isTempToken: true,
      requiresTwoFactor: true,
    });
    expect(navigate).toHaveBeenCalledWith('/admin/setup-2fa', { replace: true });
    expect(navigate).not.toHaveBeenCalledWith('/admin/dashboard', expect.anything());
  });
});
