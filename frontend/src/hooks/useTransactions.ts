import { useCallback, useEffect, useState } from 'react';
import { useAuth } from './useAuth';
import { accountActivityService } from '../services/AccountActivityService';

export interface Transaction {
  id: string;
  accountId: string;
  accountNumber: string;
  accountName: string;
  type: string;
  instrumentSymbol: string | null;
  amount: number;
  currency: string;
  description: string;
  balanceAfter: number;
  createdAtUtc: string;
  status: string;
}

export const useTransactions = (
  pageSize: number = 20,
  page: number = 1,
  refreshKey = 0
) => {
  const { token } = useAuth();
  const [transactions, setTransactions] = useState<Transaction[]>([]);
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [total, setTotal] = useState(0);

  const fetchTransactions = useCallback(async (currentPage: number = page) => {
    if (!token) {
      setTransactions([]);
      setTotal(0);
      setError('Not authenticated');
      setLoading(false);
      return;
    }

    setLoading(true);
    setError(null);
    try {
      const response = await accountActivityService.getHistory(
        pageSize,
        (currentPage - 1) * pageSize
      );
      setTransactions(response.items.map(item => ({
        id: item.id,
        accountId: item.accountId,
        accountNumber: item.accountNumber,
        accountName: item.accountName,
        type: item.activityType,
        instrumentSymbol: item.instrumentSymbol,
        amount: item.amount,
        currency: item.currency,
        description: item.description,
        balanceAfter: item.balanceAfter,
        createdAtUtc: item.createdAtUtc,
        status: item.status,
      })));
      setTotal(response.total);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'Nie udało się pobrać historii konta.');
      setTransactions([]);
      setTotal(0);
    } finally {
      setLoading(false);
    }
  }, [page, pageSize, refreshKey, token]);

  useEffect(() => {
    void fetchTransactions(page);
  }, [fetchTransactions, page]);

  return { transactions, loading, error, total, refetch: fetchTransactions };
};
