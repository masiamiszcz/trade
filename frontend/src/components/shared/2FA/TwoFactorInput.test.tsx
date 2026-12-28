import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it, vi } from 'vitest';
import { TwoFactorInput } from './TwoFactorInput';

describe('TwoFactorInput', () => {
  it('accepts and normalizes an alphanumeric recovery code when enabled', async () => {
    const user = userEvent.setup();
    const onCodeSubmit = vi.fn();
    render(<TwoFactorInput onCodeSubmit={onCodeSubmit} isLoading={false} allowBackupCode />);

    await user.click(screen.getByRole('button', { name: 'Użyj kodu zapasowego' }));
    const input = screen.getByLabelText("Kod z Authenticator'a");
    fireEvent.change(input, { target: { value: 'abcd-2345' } });

    expect(input).toHaveValue('ABCD2345');
    await waitFor(() => expect(onCodeSubmit).toHaveBeenCalledWith('ABCD2345'));
  });

  it('keeps recovery code entry unavailable when not enabled', () => {
    render(<TwoFactorInput onCodeSubmit={vi.fn()} isLoading={false} />);

    expect(screen.queryByRole('button', { name: 'Użyj kodu zapasowego' })).not.toBeInTheDocument();
  });
});
