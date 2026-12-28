import { fireEvent, render, screen } from '@testing-library/react';
import { MemoryRouter, useLocation } from 'react-router-dom';
import { describe, expect, it, vi } from 'vitest';
import { UserAccountDropdown } from './UserAccountDropdown';

vi.mock('../../hooks/useAuth', () => ({
  useAuth: () => ({ logout: vi.fn() }),
}));

const CurrentLocation = () => {
  const location = useLocation();
  return <output data-testid="location">{`${location.pathname}${location.hash}`}</output>;
};

describe('UserAccountDropdown', () => {
  it('navigates to account security from the dropdown', () => {
    render(
      <MemoryRouter initialEntries={['/dashboard']}>
        <UserAccountDropdown userName="Trader" />
        <CurrentLocation />
      </MemoryRouter>,
    );

    fireEvent.click(screen.getByRole('button', { name: 'Account menu' }));
    fireEvent.click(screen.getByRole('button', { name: 'Bezpieczeństwo' }));

    expect(screen.getByTestId('location')).toHaveTextContent(
      '/dashboard/account#account-security',
    );
  });
});
