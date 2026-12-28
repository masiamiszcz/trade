import { useState, useEffect } from 'react';
import { API_CONFIG } from '../../config/apiConfig';
import { httpClient } from '../../services/http/HttpClient';
import { useAdminAuth } from './useAdminAuth';
import { UnifiedAuditLog, PaginatedResponse } from '../../types/admin';

export interface AuditLogFilters {
  search: string;
  category: string;
  outcome: string;
  fromUtc?: string;
  toUtc?: string;
  sortBy: string;
  sortOrder: 'asc' | 'desc';
}

export const useAuditLogs = (filters: AuditLogFilters) => {
  const { token } = useAdminAuth();
  const [logs, setLogs] = useState<UnifiedAuditLog[]>([]);
  const [totalCount, setTotalCount] = useState(0);
  const [page, setPage] = useState(1);
  const [totalPages, setTotalPages] = useState(1);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [pageSize, setPageSize] = useState(25);
  const [refreshVersion, setRefreshVersion] = useState(0);

  useEffect(() => {
    if (!token) {
      setError('No authentication token found');
      setLogs([]);
      setLoading(false);
      return undefined;
    }

    setLoading(true);
    setError(null);

    let active = true;
    const timer = window.setTimeout(async () => {
      const params = new URLSearchParams({
        page: String(page),
        pageSize: String(pageSize),
        sortBy: filters.sortBy,
        sortOrder: filters.sortOrder,
      });
      if (filters.search.trim()) params.set('search', filters.search.trim());
      if (filters.category) params.set('category', filters.category);
      if (filters.outcome) params.set('outcome', filters.outcome);
      if (filters.fromUtc) params.set('fromUtc', filters.fromUtc);
      if (filters.toUtc) params.set('toUtc', filters.toUtc);

      try {
        const data = await httpClient.fetch<PaginatedResponse<UnifiedAuditLog>>({
          url: `${API_CONFIG.endpoints.adminAudit.history}?${params.toString()}`,
          method: 'GET',
        });
        if (!active) return;
        setLogs(data.items);
        setTotalCount(data.totalCount);
        setTotalPages(Math.max(1, data.totalPages ?? 1));
        setError(null);
      } catch (err) {
        if (!active) return;
        setError(err instanceof Error ? err.message : 'Nie udało się pobrać historii audytu.');
        setLogs([]);
        setTotalCount(0);
        setTotalPages(1);
      } finally {
        if (active) setLoading(false);
      }
    }, filters.search ? 300 : 0);

    return () => {
      active = false;
      window.clearTimeout(timer);
    };
  }, [token, page, pageSize, filters, refreshVersion]);

  return {
    logs,
    totalCount,
    currentPage: page,
    totalPages,
    loading,
    error,
    page,
    pageSize,
    setPage,
    setPageSize,
    refresh: () => setRefreshVersion(version => version + 1),
  };
};
