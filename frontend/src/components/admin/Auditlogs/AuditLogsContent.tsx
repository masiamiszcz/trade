import React from 'react';
import { useAuditLogs, AuditLogFilters } from '../../../hooks/admin/useAuditLogs';
import { UnifiedAuditLog } from '../../../types/admin';
import './AuditLogsContent.css';

const toUtc = (value: string): string | undefined => {
  if (!value) return undefined;
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? undefined : date.toISOString();
};

const formatDate = (value: string): string => {
  const date = new Date(value);
  return Number.isNaN(date.getTime()) ? '—' : date.toLocaleString('pl-PL');
};

const formatDetails = (value?: string | null): string => {
  if (!value) return 'Brak szczegółów';
  try {
    return JSON.stringify(JSON.parse(value), null, 2);
  } catch {
    return value;
  }
};

export const AuditLogsContent: React.FC = () => {
  const [search, setSearch] = React.useState('');
  const [category, setCategory] = React.useState('');
  const [outcome, setOutcome] = React.useState('');
  const [fromLocal, setFromLocal] = React.useState('');
  const [toLocal, setToLocal] = React.useState('');
  const [sort, setSort] = React.useState('createdAtUtc:desc');
  const [selectedLog, setSelectedLog] = React.useState<UnifiedAuditLog | null>(null);

  const [sortBy, sortOrder] = sort.split(':') as [string, 'asc' | 'desc'];
  const filters = React.useMemo<AuditLogFilters>(() => ({
    search,
    category,
    outcome,
    fromUtc: toUtc(fromLocal),
    toUtc: toUtc(toLocal),
    sortBy,
    sortOrder,
  }), [search, category, outcome, fromLocal, toLocal, sortBy, sortOrder]);

  const {
    logs,
    totalCount,
    currentPage,
    totalPages,
    loading,
    error,
    pageSize,
    setPage,
    setPageSize,
    refresh,
  } = useAuditLogs(filters);

  const resetPage = () => setPage(1);
  const updateCategory = (value: string) => {
    setCategory(value);
    resetPage();
  };
  const updateOutcome = (value: string) => {
    setOutcome(value);
    resetPage();
  };
  const updateSort = (value: string) => {
    setSort(value);
    resetPage();
  };

  return (
    <div className="audit-logs-content">
      <div className="audit-heading">
        <div>
          <h2>Historia działań</h2>
          <p>Wspólny dziennik rejestracji, działań administratorów i aktywności użytkowników.</p>
        </div>
        <button className="audit-refresh-button" type="button" onClick={refresh} disabled={loading}>
          Odśwież
        </button>
      </div>

      <div className="audit-filters">
        <label>
          Wyszukaj
          <input
            type="search"
            value={search}
            onChange={(event) => {
              setSearch(event.target.value);
              resetPage();
            }}
            placeholder="Akcja, aktor, cel, kod błędu lub ID"
          />
        </label>
        <label>
          Dziennik
          <select
            value={category}
            onChange={(event) => updateCategory(event.target.value)}
          >
            <option value="">Wszystkie</option>
            <option value="Registration">Rejestracja i logowanie</option>
            <option value="Administration">Działania administratorów</option>
            <option value="User">Działania użytkowników</option>
          </select>
        </label>
        <label>
          Wynik
          <select value={outcome} onChange={(event) => updateOutcome(event.target.value)}>
            <option value="">Wszystkie</option>
            <option value="Succeeded">Sukces</option>
            <option value="Started">Rozpoczęto</option>
            <option value="Failed">Błąd</option>
            <option value="Rejected">Odrzucono</option>
          </select>
        </label>
        <label>
          Od
          <input
            type="datetime-local"
            value={fromLocal}
            onChange={(event) => {
              setFromLocal(event.target.value);
              resetPage();
            }}
          />
        </label>
        <label>
          Do
          <input
            type="datetime-local"
            value={toLocal}
            onChange={(event) => {
              setToLocal(event.target.value);
              resetPage();
            }}
          />
        </label>
        <label>
          Sortowanie
          <select value={sort} onChange={(event) => updateSort(event.target.value)}>
            <option value="createdAtUtc:desc">Najnowsze</option>
            <option value="createdAtUtc:asc">Najstarsze</option>
          </select>
        </label>
        <label>
          Na stronie
          <select
            value={pageSize}
            onChange={(event) => {
              setPageSize(Number(event.target.value));
              resetPage();
            }}
          >
            <option value={10}>10</option>
            <option value={25}>25</option>
            <option value={50}>50</option>
            <option value={100}>100</option>
          </select>
        </label>
      </div>

      {error && <div className="audit-error" role="alert">{error}</div>}

      <div className="audit-table-wrap">
        <table className="audit-table">
          <thead>
            <tr>
              <th>Data</th>
              <th>Dziennik</th>
              <th>Aktor</th>
              <th>Akcja</th>
              <th>Wynik</th>
              <th>Cel</th>
            </tr>
          </thead>
          <tbody>
            {loading && logs.length === 0 && (
              <tr><td colSpan={6} className="audit-empty">Ładowanie wpisów…</td></tr>
            )}
            {!loading && logs.length === 0 && (
              <tr><td colSpan={6} className="audit-empty">Brak wpisów spełniających kryteria.</td></tr>
            )}
            {logs.map((log) => (
              <tr key={`${log.category}-${log.id}`} onClick={() => setSelectedLog(log)}>
                <td>{formatDate(log.createdAtUtc)}</td>
                <td><span className={`audit-category audit-category-${log.category.toLowerCase()}`}>{log.category}</span></td>
                <td>
                  <span>{log.actorName || 'Nieznany'}</span>
                  <small>{log.actorRole}{log.actorId ? ` · ${log.actorId}` : ''}</small>
                </td>
                <td className="audit-action">{log.action}</td>
                <td><span className={`audit-outcome audit-outcome-${log.outcome.toLowerCase()}`}>{log.outcome}</span></td>
                <td>{log.targetType || '—'}{log.targetId ? <small>{log.targetId}</small> : null}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <div className="audit-pagination">
        <span>{totalCount.toLocaleString('pl-PL')} wpisów · strona {currentPage} z {totalPages}</span>
        <div>
          <button type="button" onClick={() => setPage(1)} disabled={currentPage <= 1 || loading}>Pierwsza</button>
          <button type="button" onClick={() => setPage(page => Math.max(1, page - 1))} disabled={currentPage <= 1 || loading}>Poprzednia</button>
          <button type="button" onClick={() => setPage(page => Math.min(totalPages, page + 1))} disabled={currentPage >= totalPages || loading}>Następna</button>
          <button type="button" onClick={() => setPage(totalPages)} disabled={currentPage >= totalPages || loading}>Ostatnia</button>
        </div>
      </div>

      {selectedLog && (
        <div className="audit-modal-overlay" onClick={() => setSelectedLog(null)}>
          <section
            className="audit-modal"
            role="dialog"
            aria-modal="true"
            aria-labelledby="audit-modal-title"
            onClick={(event) => event.stopPropagation()}
          >
            <header>
              <div>
                <h3 id="audit-modal-title">Szczegóły wpisu</h3>
                <p>{selectedLog.action}</p>
              </div>
              <button type="button" aria-label="Zamknij szczegóły" onClick={() => setSelectedLog(null)}>×</button>
            </header>
            <dl>
              <dt>ID wpisu</dt><dd>{selectedLog.id}</dd>
              <dt>Dziennik</dt><dd>{selectedLog.category}</dd>
              <dt>Data</dt><dd>{formatDate(selectedLog.createdAtUtc)}</dd>
              <dt>Aktor</dt><dd>{selectedLog.actorName || 'Nieznany'} ({selectedLog.actorRole})</dd>
              <dt>ID aktora</dt><dd>{selectedLog.actorId || '—'}</dd>
              <dt>Wynik</dt><dd>{selectedLog.outcome}</dd>
              <dt>Kod błędu</dt><dd>{selectedLog.errorCode || '—'}</dd>
              <dt>Typ celu</dt><dd>{selectedLog.targetType || '—'}</dd>
              <dt>ID celu</dt><dd>{selectedLog.targetId || '—'}</dd>
              <dt>ID procesu</dt><dd>{selectedLog.processId || '—'}</dd>
              <dt>ID wniosku</dt><dd>{selectedLog.requestId || '—'}</dd>
              <dt>Adres IP</dt><dd>{selectedLog.ipAddress || '—'}</dd>
              <dt>User-Agent</dt><dd>{selectedLog.userAgent || '—'}</dd>
            </dl>
            <div className="audit-details">
              <strong>Szczegóły</strong>
              <pre>{formatDetails(selectedLog.details)}</pre>
            </div>
          </section>
        </div>
      )}
    </div>
  );
};
