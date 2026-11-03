import { FormEvent, useEffect, useMemo, useState } from 'react';
import {
  cfdTradingService,
  CfdPositionDirection,
  CfdTradingSpecificationDto,
} from '../../services/CfdTradingService';

interface CfdTradeDialogProps {
  symbol: string;
  direction: CfdPositionDirection;
  requestedPrice: number | null;
  priceTimestamp: string | null;
  onClose: () => void;
  onOpened: () => void;
}

export function CfdTradeDialog({
  symbol,
  direction,
  requestedPrice,
  priceTimestamp,
  onClose,
  onOpened,
}: CfdTradeDialogProps) {
  const [specification, setSpecification] = useState<CfdTradingSpecificationDto | null>(null);
  const [loadingSpecification, setLoadingSpecification] = useState(true);
  const [quantity, setQuantity] = useState('0.01');
  const [leverage, setLeverage] = useState('');
  const [submitting, setSubmitting] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [now, setNow] = useState(Date.now());

  useEffect(() => {
    const timer = window.setInterval(() => setNow(Date.now()), 1000);
    return () => window.clearInterval(timer);
  }, []);

  useEffect(() => {
    let active = true;
    setLoadingSpecification(true);
    setError(null);
    void cfdTradingService.getSpecification(symbol)
      .then((result) => {
        if (!active) return;
        setSpecification(result);
        setLeverage(String(result.minimumLeverage));
      })
      .catch((loadError: unknown) => {
        if (active) setError(loadError instanceof Error ? loadError.message : String(loadError));
      })
      .finally(() => {
        if (active) setLoadingSpecification(false);
      });
    return () => { active = false; };
  }, [symbol]);

  const numericQuantity = Number(quantity);
  const numericLeverage = Number(leverage);
  const priceAge = priceTimestamp ? now - new Date(priceTimestamp).getTime() : Infinity;
  const hasFreshPrice = requestedPrice !== null && priceAge >= 0 && priceAge <= 10_000;
  const estimates = useMemo(() => {
    if (!specification || requestedPrice === null || numericQuantity <= 0 || numericLeverage <= 0) return null;
    const notional = numericQuantity * specification.contractSize * requestedPrice;
    const accountNotional = notional * specification.quoteToAccountRate;
    return {
      notional,
      margin: accountNotional / numericLeverage,
    };
  }, [numericLeverage, numericQuantity, requestedPrice, specification]);

  const handleSubmit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    if (!specification || !hasFreshPrice || requestedPrice === null ||
      !Number.isFinite(numericQuantity) || numericQuantity <= 0 ||
      !Number.isFinite(numericLeverage) ||
      numericLeverage < specification.minimumLeverage ||
      numericLeverage > specification.maximumLeverage) return;

    setSubmitting(true);
    setError(null);
    try {
      await cfdTradingService.openPosition({
        symbol,
        direction,
        quantity: numericQuantity,
        leverage: numericLeverage,
        requestedPrice,
      });
      onOpened();
    } catch (submitError: unknown) {
      setError(submitError instanceof Error ? submitError.message : String(submitError));
    } finally {
      setSubmitting(false);
    }
  };

  const canSubmit = !loadingSpecification && !!specification && hasFreshPrice &&
    Number.isFinite(numericQuantity) && numericQuantity > 0 &&
    Number.isFinite(numericLeverage) &&
    numericLeverage >= (specification?.minimumLeverage ?? Infinity) &&
    numericLeverage <= (specification?.maximumLeverage ?? -Infinity) &&
    !submitting;

  return (
    <div className="cfd-dialog-backdrop" onMouseDown={(event) => {
      if (event.target === event.currentTarget && !submitting) onClose();
    }}>
      <section className="cfd-trade-dialog" role="dialog" aria-modal="true" aria-labelledby="cfd-trade-title">
        <header className="cfd-trade-dialog-header">
          <div>
            <span className="cfd-toolbar-label">Nowa pozycja CFD</span>
            <h2 id="cfd-trade-title" className={`is-${direction.toLowerCase()}`}>
              {direction} · {symbol}
            </h2>
          </div>
          <button type="button" className="cfd-dialog-close" onClick={onClose} disabled={submitting} aria-label="Zamknij">
            ×
          </button>
        </header>

        {loadingSpecification ? (
          <p className="cfd-trade-state">Pobieranie parametrów instrumentu…</p>
        ) : (
          <form onSubmit={(event) => void handleSubmit(event)}>
            {error && <p className="cfd-trade-error" role="alert">{error}</p>}
            {!error && !hasFreshPrice && (
              <p className="cfd-trade-error" role="alert">Cena jest niedostępna lub nieaktualna. Poczekaj na nowe notowanie.</p>
            )}
            {specification && (
              <>
                <div className="cfd-trade-price">
                  Cena rynkowa
                  <strong>{requestedPrice?.toLocaleString(undefined, { maximumFractionDigits: 8 }) ?? '—'} {specification.quoteCurrency}</strong>
                </div>
                <label className="cfd-trade-field">
                  Ilość kontraktów
                  <input
                    type="number"
                    min="0.00000001"
                    step="any"
                    value={quantity}
                    onChange={(event) => setQuantity(event.target.value)}
                    required
                  />
                </label>
                <label className="cfd-trade-field">
                  Dźwignia ({specification.minimumLeverage}–{specification.maximumLeverage}×)
                  <input
                    type="number"
                    min={specification.minimumLeverage}
                    max={specification.maximumLeverage}
                    step="any"
                    value={leverage}
                    onChange={(event) => setLeverage(event.target.value)}
                    required
                  />
                </label>
                {estimates && (
                  <dl className="cfd-trade-estimate">
                    <div><dt>Wartość nominalna</dt><dd>{estimates.notional.toLocaleString(undefined, { maximumFractionDigits: 2 })} {specification.quoteCurrency}</dd></div>
                    <div><dt>Szacowany margin</dt><dd>{estimates.margin.toLocaleString(undefined, { maximumFractionDigits: 2 })} {specification.accountCurrency}</dd></div>
                  </dl>
                )}
              </>
            )}
            <footer className="cfd-trade-dialog-actions">
              <button type="button" className="cfd-option-button" onClick={onClose} disabled={submitting}>Anuluj</button>
              <button type="submit" className={`cfd-trade-submit is-${direction.toLowerCase()}`} disabled={!canSubmit}>
                {submitting ? 'Wysyłanie…' : `Otwórz ${direction}`}
              </button>
            </footer>
          </form>
        )}
      </section>
    </div>
  );
}
