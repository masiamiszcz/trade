import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import type { LoginRequest, RegisterRequest } from '../types';
import { useAuth } from '../hooks/useAuth';
import { authService } from '../services/AuthenticationService';
import { UserRegisterPage } from './UserRegisterPage';

const { navigate } = vi.hoisted(() => ({
  navigate: vi.fn(),
}));

vi.mock('react-router-dom', async (importOriginal) => {
  const actual = await importOriginal<typeof import('react-router-dom')>();
  return {
    ...actual,
    useNavigate: () => navigate,
  };
});

vi.mock('../hooks/useAuth', () => ({
  useAuth: vi.fn(),
}));

vi.mock('../services/AuthenticationService', () => ({
  authService: {
    userRegisterInitial: vi.fn(),
    userResendRegistrationConfirmation: vi.fn(),
  },
}));

const setTempSession = vi.fn();
const clearTempSession = vi.fn();

describe('UserRegisterPage', () => {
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
      setTempSession,
      clearTempSession,
    });
    vi.mocked(authService.userRegisterInitial).mockResolvedValue({
      registrationId: 'registration-test-id',
      expiresAtUtc: '2026-12-29T12:00:00Z',
      message: 'Check your email',
    });
  });

  it('shows validation errors, keeps submission disabled, and does not call the API for invalid data', async () => {
    const user = userEvent.setup();
    render(<UserRegisterPage />);

    await user.type(screen.getByLabelText('Email'), 'invalid-email');
    await user.tab();

    expect(screen.getByText('Podaj prawidłowy adres email.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Wyślij link potwierdzający' })).toBeDisabled();
    expect(authService.userRegisterInitial).not.toHaveBeenCalled();
  });

  it('submits valid data and shows the email confirmation instructions', async () => {
    const user = userEvent.setup();
    const { container } = render(<UserRegisterPage />);

    await user.type(screen.getByLabelText('Nazwa użytkownika'), 'trader_01');
    await user.type(screen.getByLabelText('Email'), 'trader@example.com');
    await user.type(screen.getByLabelText('Imię'), 'Jan');
    await user.type(screen.getByLabelText('Nazwisko'), 'Kowalski');
    await user.type(screen.getByLabelText('Hasło'), 'Secure1!');

    const submitButton = container.querySelector<HTMLButtonElement>('button[type="submit"]');
    if (!submitButton) {
      throw new Error('Registration submit button was not rendered.');
    }
    expect(submitButton).toBeEnabled();
    await user.click(submitButton);

    await waitFor(() => {
      expect(authService.userRegisterInitial).toHaveBeenCalledWith({
        username: 'trader_01',
        email: 'trader@example.com',
        firstName: 'Jan',
        lastName: 'Kowalski',
        password: 'Secure1!',
        baseCurrency: 'PLN',
      });
    });
    expect(authService.userRegisterInitial).toHaveBeenCalledTimes(1);
    expect(await screen.findByText(/Wysłaliśmy link potwierdzający/)).toBeInTheDocument();
    expect(screen.getByText('trader@example.com')).toBeInTheDocument();
    expect(setTempSession).not.toHaveBeenCalled();
    expect(navigate).not.toHaveBeenCalledWith('/register/2fa-setup', expect.anything());
  });

  it('resends the confirmation email for the pending registration', async () => {
    vi.mocked(authService.userResendRegistrationConfirmation).mockResolvedValue({
      registrationId: 'registration-test-id',
      expiresAtUtc: '2026-12-29T12:00:00Z',
      message: 'If registration is pending, a new link was sent.',
    });

    const user = userEvent.setup();
    const { container } = render(<UserRegisterPage />);
    await user.type(screen.getByLabelText('Nazwa użytkownika'), 'trader_01');
    await user.type(screen.getByLabelText('Email'), 'trader@example.com');
    await user.type(screen.getByLabelText('Imię'), 'Jan');
    await user.type(screen.getByLabelText('Nazwisko'), 'Kowalski');
    await user.type(screen.getByLabelText('Hasło'), 'Secure1!');

    const submitButton = container.querySelector<HTMLButtonElement>('button[type="submit"]');
    if (!submitButton) {
      throw new Error('Registration submit button was not rendered.');
    }
    await user.click(submitButton);
    await user.click(await screen.findByRole('button', { name: 'Wyślij link ponownie' }));

    await waitFor(() => {
      expect(authService.userResendRegistrationConfirmation).toHaveBeenCalledWith('registration-test-id');
    });
    expect(await screen.findByText('If registration is pending, a new link was sent.')).toBeInTheDocument();
  });

  it('redirects an already authenticated user to the dashboard', async () => {
    vi.mocked(useAuth).mockReturnValue({
      token: 'existing-token',
      isAuthenticated: true,
      login: vi.fn(async (_payload: LoginRequest) => ({ error: { message: 'unused' } })),
      register: vi.fn(async (_payload: RegisterRequest) => ({ error: { message: 'unused' } })),
      logout: vi.fn(),
      tempToken: null,
      sessionId: null,
      requires2FA: false,
      setTempSession,
      clearTempSession,
    });

    render(<UserRegisterPage />);

    await waitFor(() => {
      expect(navigate).toHaveBeenCalledWith('/dashboard', { replace: true });
    });
    expect(authService.userRegisterInitial).not.toHaveBeenCalled();
  });
});
