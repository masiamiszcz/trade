import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import type { LoginRequest, RegisterRequest } from '../types';
import { useAuth } from '../hooks/useAuth';
import { authService } from '../services/AuthenticationService';
import { ApiError } from '../services/http/ApiError';
import { LoginPage } from './LoginPage';

const { navigate } = vi.hoisted(() => ({ navigate: vi.fn() }));

vi.mock('react-router-dom', async (importOriginal) => {
  const actual = await importOriginal<typeof import('react-router-dom')>();
  return {
    ...actual,
    useNavigate: () => navigate,
    useLocation: () => ({ state: null }),
  };
});

vi.mock('../hooks/useAuth', () => ({ useAuth: vi.fn() }));
vi.mock('../services/AuthenticationService', () => ({
  authService: { userLoginInitial: vi.fn() },
}));

describe('LoginPage blocked account feedback', () => {
  beforeEach(() => {
    vi.mocked(useAuth).mockReturnValue({
      token: null,
      isAuthenticated: false,
      login: vi.fn(async (_payload: LoginRequest) => ({ error: { message: 'unused' } })),
      register: vi.fn(async (_payload: RegisterRequest) => ({ error: { message: 'unused' } })),
      logout: vi.fn(),
      tempToken: null,
      sessionId: null,
      requires2FA: false,
      setTempSession: vi.fn(),
      clearTempSession: vi.fn(),
    });
  });

  it('displays the local expiration time for a temporary block', async () => {
    const blockedUntilUtc = '2026-12-29T18:45:00Z';
    vi.mocked(authService.userLoginInitial).mockRejectedValue(new ApiError(
      'Konto użytkownika jest zablokowane.',
      403,
      'request-id',
      { code: 'USER_BLOCKED', blockedUntilUtc, isPermanent: false },
    ));

    const user = userEvent.setup();
    render(<MemoryRouter><LoginPage /></MemoryRouter>);
    await user.type(screen.getByLabelText('Nazwa użytkownika lub email'), 'trader@example.com');
    await user.type(screen.getByLabelText('Hasło'), 'password');
    await user.click(screen.getByRole('button', { name: 'Zaloguj się' }));

    const formattedTime = new Intl.DateTimeFormat('pl-PL', {
      dateStyle: 'long',
      timeStyle: 'short',
    }).format(new Date(blockedUntilUtc));
    await waitFor(() => {
      expect(screen.getByRole('alert')).toHaveTextContent(
        `Możliwość ponownego logowania od ${formattedTime}.`,
      );
    });
  });

  it('displays administrator contact guidance for a permanent block', async () => {
    vi.mocked(authService.userLoginInitial).mockRejectedValue(new ApiError(
      'Konto użytkownika jest zablokowane.',
      403,
      'request-id',
      { code: 'USER_BLOCKED', blockedUntilUtc: null, isPermanent: true },
    ));

    const user = userEvent.setup();
    render(<MemoryRouter><LoginPage /></MemoryRouter>);
    await user.type(screen.getByLabelText('Nazwa użytkownika lub email'), 'trader@example.com');
    await user.type(screen.getByLabelText('Hasło'), 'password');
    await user.click(screen.getByRole('button', { name: 'Zaloguj się' }));

    await waitFor(() => {
      expect(screen.getByRole('alert')).toHaveTextContent(
        'Blokada jest stała. Skontaktuj się z administratorem.',
      );
    });
  });
});
