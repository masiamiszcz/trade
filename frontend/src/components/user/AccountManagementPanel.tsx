import React, { FormEvent, useCallback, useEffect, useState } from 'react';
import { AccountDto } from '../../types';
import {
  accountActivityService,
  AccountTransferQuote,
  CreateSubaccountRequest,
} from '../../services/AccountActivityService';
import './AccountManagementPanel.css';

type AccountAction =
  | { kind: 'deposit'; account: AccountDto }
  | { kind: 'withdraw'; account: AccountDto }
  | { kind: 'transfer' }
  | { kind: 'create' }
  | null;

const ACCOUNT_CURRENCIES = ['PLN', 'EUR', 'USD', 'GBP'];
const SUBACCOUNT_PILLARS: CreateSubaccountRequest['pillar'][] = ['Crypto', 'Cfd', 'Stocks'];
const MAX_SUBACCOUNTS = 5;

interface AccountManagementPanelProps {
  onActivity?: () => void;
}

export const AccountManagementPanel: React.FC<AccountManagementPanelProps> = ({ onActivity }) => {
  const [accounts, setAccounts] = useState<AccountDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [action, setAction] = useState<AccountAction>(null);
  const [amount, setAmount] = useState('');
  const [description, setDescription] = useState('');
  const [fromAccountId, setFromAccountId] = useState('');
  const [toAccountId, setToAccountId] = useState('');
  const [quote, setQuote] = useState<AccountTransferQuote | null>(null);
  const [subaccountName, setSubaccountName] = useState('');
  const [subaccountPillar, setSubaccountPillar] = useState<CreateSubaccountRequest['pillar']>('Crypto');
  const [subaccountCurrency, setSubaccountCurrency] = useState('USD');
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);

  const refreshAccounts = useCallback(async () => {
    setLoading(true);
    setError(null);
    try {
      const result = await accountActivityService.getAccounts();
      setAccounts(result);
      setFromAccountId(result[0]?.id ?? '');
      setToAccountId(result[1]?.id ?? '');
    } catch (fetchError: unknown) {
      setError(fetchError instanceof Error ? fetchError.message : 'Nie udało się pobrać rachunków.');
    } finally {
      setLoading(false);
    }
  }, []);

  useEffect(() => {
    void refreshAccounts();
  }, [refreshAccounts]);

  const openAction = (nextAction: AccountAction) => {
    setAction(nextAction);
    setAmount('');
    setDescription('');
    setQuote(null);
    setError(null);
    setNotice(null);
    if (nextAction?.kind === 'transfer') {
      setFromAccountId(accounts[0]?.id ?? '');
      setToAccountId(accounts.find((account) => account.id !== accounts[0]?.id)?.id ?? '');
    }
  };

  const finishSuccessfulOperation = async (message: string) => {
    setAction(null);
    setNotice(message);
    await refreshAccounts();
    onActivity?.();
  };

  const submitCashOperation = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (action?.kind !== 'deposit' && action?.kind !== 'withdraw') return;

    setSaving(true);
    setError(null);
    try {
      const value = Number(amount);
      if (action.kind === 'deposit') {
        await accountActivityService.deposit(action.account.id, value, description);
        await finishSuccessfulOperation('Wpłata symulowana została zapisana.');
      } else {
        await accountActivityService.withdraw(action.account.id, value, description);
        await finishSuccessfulOperation('Wypłata symulowana została zapisana.');
      }
    } catch (operationError: unknown) {
      setError(operationError instanceof Error ? operationError.message : 'Operacja nie powiodła się.');
    } finally {
      setSaving(false);
    }
  };

  const requestTransferQuote = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setSaving(true);
    setError(null);
    setQuote(null);
    try {
      const result = await accountActivityService.getTransferQuote(
        fromAccountId,
        toAccountId,
        Number(amount)
      );
      setQuote(result);
    } catch (quoteError: unknown) {
      setError(quoteError instanceof Error ? quoteError.message : 'Nie udało się pobrać kursu przelewu.');
    } finally {
      setSaving(false);
    }
  };

  const confirmTransfer = async () => {
    if (!quote) return;
    setSaving(true);
    setError(null);
    try {
      await accountActivityService.transfer({
        fromAccountId: quote.fromAccountId,
        toAccountId: quote.toAccountId,
        amount: quote.sourceAmount,
        quotedDestinationAmount: quote.destinationAmount,
        quotedExchangeRate: quote.exchangeRate,
        quoteExpiresAtUtc: quote.expiresAtUtc,
        description,
      });
      await finishSuccessfulOperation('Przelew został wykonany i zapisany w historii obu rachunków.');
    } catch (transferError: unknown) {
      setError(transferError instanceof Error ? transferError.message : 'Przelew nie powiódł się.');
      setQuote(null);
    } finally {
      setSaving(false);
    }
  };

  const createSubaccount = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    setSaving(true);
    setError(null);
    try {
      await accountActivityService.createSubaccount({
        name: subaccountName,
        pillar: subaccountPillar,
        currency: subaccountCurrency,
      });
      setSubaccountName('');
      await finishSuccessfulOperation('Rachunek podrzędny został utworzony.');
    } catch (createError: unknown) {
      setError(createError instanceof Error ? createError.message : 'Nie udało się utworzyć rachunku.');
    } finally {
      setSaving(false);
    }
  };

  const subaccountCount = accounts.filter((account) => account.accountType === 'Subaccount').length;
  const canCreateSubaccount = subaccountCount < MAX_SUBACCOUNTS;

  return (
    <section className="account-management" aria-label="Zarządzanie rachunkami">
      <header className="account-management-header">
        <div>
          <h2>Twoje rachunki</h2>
          <p>Operacje są symulowane i natychmiast odzwierciedlane w saldzie.</p>
        </div>
        <div className="account-management-actions">
          <button
            type="button"
            className="account-action-button secondary"
            onClick={() => openAction({ kind: 'transfer' })}
            disabled={accounts.length < 2}
            title={accounts.length < 2 ? 'Utwórz drugi rachunek, aby wykonać przelew.' : undefined}
          >
            Przelej między rachunkami
          </button>
          <button
            type="button"
            className="account-action-button"
            onClick={() => openAction({ kind: 'create' })}
            disabled={!canCreateSubaccount}
          >
            Dodaj rachunek
          </button>
        </div>
      </header>

      <p className="account-limit-note">
        Rachunki podrzędne: {subaccountCount}/{MAX_SUBACCOUNTS}
      </p>
      {error && !action && <p className="account-feedback error" role="alert">{error}</p>}
      {notice && <p className="account-feedback success" role="status">{notice}</p>}
      {loading ? (
        <p className="account-empty-state">Ładowanie rachunków…</p>
      ) : accounts.length === 0 ? (
        <p className="account-empty-state">Nie znaleziono rachunków.</p>
      ) : (
        <div className="account-card-grid">
          {accounts.map((account) => (
            <article className="managed-account-card" key={account.id}>
              <div className="managed-account-heading">
                <div>
                  <span className="managed-account-pillar">{account.pillar} · {account.accountType}</span>
                  <h3>{account.name}</h3>
                  <p>{account.accountNumber}</p>
                </div>
                <span className={`managed-account-status ${account.status.toLowerCase()}`}>
                  {account.status}
                </span>
              </div>
              <div className="managed-account-balance">
                <span>Dostępne środki</span>
                <strong>{account.availableBalance.toLocaleString('pl-PL', {
                  minimumFractionDigits: 2,
                  maximumFractionDigits: 2,
                })} {account.currency}</strong>
              </div>
              <p className="managed-account-reserved">
                Zarezerwowane: {account.reservedBalance.toLocaleString('pl-PL', {
                  minimumFractionDigits: 2,
                  maximumFractionDigits: 2,
                })} {account.currency}
              </p>
              <div className="managed-account-actions">
                <button type="button" onClick={() => openAction({ kind: 'deposit', account })}>
                  Wpłać
                </button>
                <button type="button" onClick={() => openAction({ kind: 'withdraw', account })}>
                  Wypłać
                </button>
              </div>
            </article>
          ))}
        </div>
      )}
      {!canCreateSubaccount && (
        <p className="account-limit-note">Osiągnięto limit {MAX_SUBACCOUNTS} rachunków podrzędnych.</p>
      )}

      {action && (
        <div className="account-modal-backdrop" role="presentation" onMouseDown={(event) => {
          if (event.target === event.currentTarget && !saving) setAction(null);
        }}>
          <section className="account-operation-dialog" role="dialog" aria-modal="true">
            <button
              type="button"
              className="account-dialog-close"
              aria-label="Zamknij"
              onClick={() => setAction(null)}
              disabled={saving}
            >
              ×
            </button>
            {action.kind === 'create' ? (
              <form onSubmit={createSubaccount}>
                <h3>Utwórz rachunek podrzędny</h3>
                <label>
                  Nazwa rachunku
                  <input
                    value={subaccountName}
                    onChange={(event) => setSubaccountName(event.target.value)}
                    maxLength={100}
                    required
                  />
                </label>
                <label>
                  Kategoria
                  <select
                    value={subaccountPillar}
                    onChange={(event) => setSubaccountPillar(event.target.value as CreateSubaccountRequest['pillar'])}
                  >
                    {SUBACCOUNT_PILLARS.map((pillar) => (
                      <option key={pillar} value={pillar}>{pillar}</option>
                    ))}
                  </select>
                </label>
                <label>
                  Waluta rachunku
                  <select
                    value={subaccountCurrency}
                    onChange={(event) => setSubaccountCurrency(event.target.value)}
                  >
                    {ACCOUNT_CURRENCIES.map((currency) => (
                      <option key={currency} value={currency}>{currency}</option>
                    ))}
                  </select>
                </label>
                <DialogError error={error} />
                <button type="submit" className="account-action-button" disabled={saving}>
                  {saving ? 'Tworzenie…' : 'Utwórz rachunek'}
                </button>
              </form>
            ) : action.kind === 'transfer' ? (
              <form onSubmit={requestTransferQuote}>
                <h3>Przelew między rachunkami</h3>
                <label>
                  Z rachunku
                  <select
                    value={fromAccountId}
                    onChange={(event) => {
                      setFromAccountId(event.target.value);
                      setQuote(null);
                    }}
                    required
                  >
                    {accounts.map((account) => (
                      <option key={account.id} value={account.id}>
                        {account.name} · {account.availableBalance.toFixed(2)} {account.currency}
                      </option>
                    ))}
                  </select>
                </label>
                <label>
                  Na rachunek
                  <select
                    value={toAccountId}
                    onChange={(event) => {
                      setToAccountId(event.target.value);
                      setQuote(null);
                    }}
                    required
                  >
                    {accounts.filter((account) => account.id !== fromAccountId).map((account) => (
                      <option key={account.id} value={account.id}>
                        {account.name} · {account.currency}
                      </option>
                    ))}
                  </select>
                </label>
                <label>
                  Kwota do wysłania
                  <input
                    type="number"
                    min="0.01"
                    step="0.01"
                    value={amount}
                    onChange={(event) => {
                      setAmount(event.target.value);
                      setQuote(null);
                    }}
                    required
                  />
                </label>
                <label>
                  Opis (opcjonalnie)
                  <input
                    value={description}
                    onChange={(event) => setDescription(event.target.value)}
                    maxLength={200}
                  />
                </label>
                {quote ? (
                  <div className="transfer-confirmation" aria-live="polite">
                    <h4>Potwierdź przewalutowanie i przelew</h4>
                    <p>Obciążenie: <strong>{quote.sourceAmount.toLocaleString('pl-PL', {
                      minimumFractionDigits: 2,
                      maximumFractionDigits: 2,
                    })} {quote.fromCurrency}</strong></p>
                    <p>Kurs: <strong>1 {quote.fromCurrency} = {quote.exchangeRate.toLocaleString('pl-PL', {
                      minimumFractionDigits: 4,
                      maximumFractionDigits: 8,
                    })} {quote.toCurrency}</strong></p>
                    <p>Odbiorca otrzyma: <strong>{quote.destinationAmount.toLocaleString('pl-PL', {
                      minimumFractionDigits: 2,
                      maximumFractionDigits: 2,
                    })} {quote.toCurrency}</strong></p>
                    <p className="quote-expiry">
                      Kwotowanie ważne do {new Date(quote.expiresAtUtc).toLocaleTimeString('pl-PL')}.
                    </p>
                    <button
                      type="button"
                      className="account-action-button"
                      onClick={() => void confirmTransfer()}
                      disabled={saving}
                    >
                      {saving ? 'Wykonywanie…' : 'Potwierdź przelew'}
                    </button>
                  </div>
                ) : (
                  <button type="submit" className="account-action-button" disabled={saving || !toAccountId}>
                    {saving ? 'Pobieranie kursu…' : 'Sprawdź kwotowanie'}
                  </button>
                )}
                <DialogError error={error} />
              </form>
            ) : (
              <form onSubmit={submitCashOperation}>
                <h3>{action.kind === 'deposit' ? 'Wpłata symulowana' : 'Wypłata symulowana'}</h3>
                <p className="operation-account-summary">
                  {action.account.name} · dostępne: {action.account.availableBalance.toFixed(2)} {action.account.currency}
                </p>
                <label>
                  Kwota ({action.account.currency})
                  <input
                    type="number"
                    min="0.01"
                    step="0.01"
                    value={amount}
                    onChange={(event) => setAmount(event.target.value)}
                    required
                  />
                </label>
                <label>
                  Opis (opcjonalnie)
                  <input
                    value={description}
                    onChange={(event) => setDescription(event.target.value)}
                    maxLength={200}
                  />
                </label>
                <p className="simulation-warning">
                  To operacja demonstracyjna — nie jest prawdziwym przelewem bankowym.
                </p>
                <DialogError error={error} />
                <button type="submit" className="account-action-button" disabled={saving}>
                  {saving ? 'Zapisywanie…' : action.kind === 'deposit' ? 'Potwierdź wpłatę' : 'Potwierdź wypłatę'}
                </button>
              </form>
            )}
          </section>
        </div>
      )}
    </section>
  );
};

const DialogError: React.FC<{ error: string | null }> = ({ error }) =>
  error ? <p className="account-feedback error" role="alert">{error}</p> : null;
