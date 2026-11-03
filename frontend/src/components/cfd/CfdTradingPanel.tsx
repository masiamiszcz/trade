import { useCallback, useEffect, useState } from 'react';
import { cfdTradingService, CfdPositionDto, CfdTransactionDto } from '../../services/CfdTradingService';
import type { PriceUpdate } from '../../services/SignalRService';

interface CfdTradingPanelProps {
  prices: Record<string, PriceUpdate>;
  availableBalance: number | null;
  accountCurrency: string;
  onPositionsChange: (symbols: string[]) => void;
  onAccountChanged: () => void;
}

const isFreshPrice = (update?: PriceUpdate) => {
  if (!update || !Number.isFinite(update.price) || update.price <= 0) return false;
  const age = Date.now() - new Date(update.timestamp).getTime();
  return age >= 0 && age <= 10_000;
};

const formatMoney = (value: number, currency: string) =>
  `${value.toLocaleString(undefined, { minimumFractionDigits: 2, maximumFractionDigits: 2 })} ${currency}`;

export function CfdTradingPanel({
  prices,
  availableBalance,
  accountCurrency,
  onPositionsChange,
  onAccountChanged,
}: CfdTradingPanelProps) {
  const [positions, setPositions] = useState<CfdPositionDto[]>([]);
  const [transactions, setTransactions] = useState<CfdTransactionDto[]>([]);
  const [loading, setLoading] = useState(true);
  const [closingId, setClosingId] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const refresh = useCallback(async () => {
    setLoading(true);
    setError(null);
    const [positionsResult, historyResult] = await Promise.allSettled([
      cfdTradingService.getPositions(true),
      cfdTradingService.getTransactions(10),
    ]);
    const errors: string[] = [];

    if (positionsResult.status === 'fulfilled') {
      setPositions(positionsResult.value);
      onPositionsChange(positionsResult.value.map((position) => position.symbol.toUpperCase()));
    } else {
      errors.push(positionsResult.reason instanceof Error
        ? positionsResult.reason.message
        : String(positionsResult.reason));
    }

    if (historyResult.status === 'fulfilled') {
      setTransactions(historyResult.value.items);
    } else {
      errors.push(historyResult.reason instanceof Error
        ? historyResult.reason.message
        : String(historyResult.reason));
    }

    setError(errors.length > 0 ? errors.join(' ') : null);
    setLoading(false);
  }, [onPositionsChange]);

  useEffect(() => { void refresh(); }, [refresh]);

  const closePosition = async (position: CfdPositionDto) => {
    const price = prices[position.symbol.toUpperCase()];
    if (!isFreshPrice(price)) return;
    setClosingId(position.id);
    setError(null);
    try {
      await cfdTradingService.closePosition(position.id, price.price);
      await refresh();
      onAccountChanged();
    } catch (closeError: unknown) {
      setError(closeError instanceof Error ? closeError.message : String(closeError));
    } finally {
      setClosingId(null);
    }
  };

  return (
    <section className="cfd-trading-panel" aria-label="Handel CFD">
      <div className="cfd-trading-panel-heading">
        <div><span className="cfd-toolbar-label">Portfel CFD</span><h2>Pozycje i historia</h2></div>
        {availableBalance !== null && (
          <p className="cfd-trading-balance">
            Dostępne saldo: <strong>{formatMoney(availableBalance, accountCurrency)}</strong>
          </p>
        )}
        <button type="button" className="cfd-option-button" onClick={() => void refresh()} disabled={loading}>
          {loading ? 'Ładowanie…' : 'Odśwież'}
        </button>
      </div>
      {error && <p className="cfd-trade-error" role="alert">{error}</p>}

      <h3>Otwarte pozycje</h3>
      {loading && positions.length === 0 ? (
        <p className="cfd-trade-state">Pobieranie pozycji…</p>
      ) : positions.length === 0 ? (
        <p className="cfd-trade-state">Nie masz otwartych pozycji CFD.</p>
      ) : (
        <div className="cfd-trading-table-wrap">
          <table className="cfd-trading-table">
            <thead><tr><th>Instrument</th><th>Kierunek</th><th>Ilość</th><th>Dźwignia</th><th>Cena wejścia</th><th>Margin</th><th /></tr></thead>
            <tbody>{positions.map((position) => {
              const price = prices[position.symbol.toUpperCase()];
              const canClose = isFreshPrice(price);
              return (
                <tr key={position.id}>
                  <td>{position.symbol}</td>
                  <td className={`is-${position.direction.toLowerCase()}`}>{position.direction}</td>
                  <td>{position.quantity}</td>
                  <td>{position.leverage}×</td>
                  <td>{formatMoney(position.entryPrice, position.quoteCurrency)}</td>
                  <td>{formatMoney(position.reservedMargin, position.currency)}</td>
                  <td>
                    <button
                      type="button"
                      className="cfd-close-position"
                      onClick={() => void closePosition(position)}
                      disabled={!canClose || closingId === position.id}
                      title={canClose ? 'Zamknij pozycję po bieżącej cenie rynkowej' : 'Oczekiwanie na świeżą cenę tego instrumentu'}
                    >
                      {closingId === position.id ? 'Zamykanie…' : 'Zamknij'}
                    </button>
                  </td>
                </tr>
              );
            })}</tbody>
          </table>
        </div>
      )}

      <h3>Ostatnie transakcje</h3>
      {transactions.length === 0 ? (
        <p className="cfd-trade-state">{loading ? 'Pobieranie historii…' : 'Brak transakcji CFD.'}</p>
      ) : (
        <div className="cfd-trading-table-wrap">
          <table className="cfd-trading-table">
            <thead><tr><th>Data</th><th>Instrument</th><th>Operacja</th><th>Ilość</th><th>Cena</th><th>Wynik</th></tr></thead>
            <tbody>{transactions.map((transaction) => (
              <tr key={transaction.id}>
                <td>{new Date(transaction.createdAtUtc).toLocaleString()}</td>
                <td>{transaction.symbol}</td>
                <td>{transaction.type} · {transaction.direction}</td>
                <td>{transaction.quantity}</td>
                <td>{formatMoney(transaction.executionPrice, transaction.quoteCurrency)}</td>
                <td>{formatMoney(transaction.realizedPnl, transaction.currency)}</td>
              </tr>
            ))}</tbody>
          </table>
        </div>
      )}
    </section>
  );
}
