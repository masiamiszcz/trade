import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import type { LoginRequest, RegisterRequest } from '../types';
import { useAuth } from '../hooks/useAuth';
import { authService } from '../services/AuthenticationService';
import { UserConfirmEmailPage } from './UserConfirmEmailPage';

const { navigate, setTempSession } = vi.hoisted(() => ({
  navigate: vi.fn(),
  setTempSession: vi.fn(),
}));

vi.mock('react-router-dom', async (importOriginal) => {
  const actual = await importOriginal<typeof import('react-router-dom')>();
  return {
    ...actual,
    useNavigate: () => navigate,
  };
});

vi.mock('../hooks/useAuth', () => ({ useAuth: vi.fn() }));
vi.mock('../services/AuthenticationService', () => ({
  authService: { userConfirmRegistrationEmail: vi.fn() },
}));

describe('UserConfirmEmailPage', () => {
  beforeEach(() => {
    navigate.mockReset();
    setTempSession.mockReset();
    vi.mocked(useAuth).mockReturnValue({
      token: null,
      isAuthenticated: false,
      login: vi.fn(async (_payload: LoginRequest) => ({ error: { message: 'unused' } })),
      register: vi.fn(async (_payload: RegisterRequest) => ({ error: { message: 'unused' } })),
      logout: vi.fn(),
      tempToken: null,
      sessionId: null,
      requires2FA: false,
      setTempSession,
      clearTempSession: vi.fn(),
    });
    vi.mocked(authService.userConfirmRegistrationEmail).mockResolvedValue({
      token: 'registration-temp-token',
      sessionId: 'registration-session',
      qrCodeDataUrl: 'data:image/png;base64,test',
      manualKey: 'TESTKEY',
      message: 'Email confirmed',
    });
  });

  it('confirms the link on explicit action and transfers the temp session to 2FA setup', async () => {
    const user = userEvent.setup();
    render(
      <MemoryRouter initialEntries={['/register/verify-email#token=verification-token']}>
        <UserConfirmEmailPage />
      </MemoryRouter>,
    );

    await user.click(screen.getByRole('button', { name: 'Potwierdź adres e-mail' }));

    await waitFor(() => {
      expect(authService.userConfirmRegistrationEmail).toHaveBeenCalledWith('verification-token');
    });
    expect(setTempSession).toHaveBeenCalledWith('registration-temp-token', 'registration-session');
    expect(navigate).toHaveBeenCalledWith('/register/2fa-setup', {
      state: {
        qrCodeDataUrl: 'data:image/png;base64,test',
        manualKey: 'TESTKEY',
        message: 'Email confirmed',
      },
      replace: true,
    });
  });

  it('does not call the confirmation API when the link has no token', async () => {
    render(
      <MemoryRouter initialEntries={['/register/verify-email']}>
        <UserConfirmEmailPage />
      </MemoryRouter>,
    );

    expect(screen.getByRole('button', { name: 'Potwierdź adres e-mail' })).toBeDisabled();
    expect(authService.userConfirmRegistrationEmail).not.toHaveBeenCalled();
  });
});
