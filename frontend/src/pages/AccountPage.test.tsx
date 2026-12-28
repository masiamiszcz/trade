import { render, screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { AccountPage } from './AccountPage';

vi.mock('../services/AuthenticationService', () => ({
  authService: {
    userGet2FAStatus: vi.fn().mockResolvedValue({
      twoFactorEnabled: true,
      remainingBackupCodes: 5,
    }),
    userSetup2FAInitial: vi.fn(),
    userSetup2FAEnable: vi.fn(),
    userRegenerateBackupCodes: vi.fn(),
  },
}));

describe('AccountPage security view', () => {
  it('shows only 2FA and backup-code security controls', async () => {
    render(<AccountPage />);

    expect(await screen.findByRole('heading', { name: 'Bezpieczeństwo konta' })).toBeInTheDocument();
    expect(await screen.findByRole('button', { name: 'Wygeneruj nowe kody zapasowe' })).toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Twoje rachunki' })).not.toBeInTheDocument();
    expect(screen.queryByRole('heading', { name: 'Historia Transakcji' })).not.toBeInTheDocument();
  });
});
