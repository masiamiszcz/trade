import { useCallback, useState, useEffect, useRef } from 'react';
import { httpClient } from '../../services/http/HttpClient';
import { API_CONFIG } from '../../config/apiConfig';
import { useAdminAuth } from './useAdminAuth';

export interface UserListItem {
  id: string;
  userName: string;
  email: string;
  firstName: string;
  lastName: string;
  role: string;
  status: string;
  createdAtUtc: string;
  isBlocked: boolean;
  blockedUntilUtc: string | null;
}

export interface GetUsersResponse {
  $values: UserListItem[];
}

export const useGetUsers = () => {
  const { token } = useAdminAuth();
  const [users, setUsers] = useState<UserListItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);
  const prevUsersRef = useRef<string>('');
  const hasLoadedRef = useRef(false);
  const requestInFlightRef = useRef(false);

  const fetchUsers = useCallback(async () => {
    if (!token) {
      setError('Not authenticated');
      hasLoadedRef.current = true;
      setLoading(false);
      return;
    }

    if (requestInFlightRef.current) return;
    requestInFlightRef.current = true;

    const isInitialLoad = !hasLoadedRef.current;
    if (isInitialLoad) setLoading(true);
    setError(null);

    try {
      const data = await httpClient.fetch<UserListItem[] | GetUsersResponse>({
        url: API_CONFIG.endpoints.adminUsers.all,
        method: 'GET',
      });
      const newUsers = Array.isArray(data) ? data : data?.$values;
      if (!Array.isArray(newUsers)) {
        throw new Error('Nieprawidłowa odpowiedź podczas pobierania użytkowników.');
      }

      const newUsersStr = JSON.stringify(newUsers);
      if (newUsersStr !== prevUsersRef.current) {
        prevUsersRef.current = newUsersStr;
        setUsers(newUsers);
      }
    } catch (err) {
      const message = err instanceof Error ? err.message : 'Nie udało się pobrać użytkowników.';
      setError(message);
      console.error('Error fetching users:', err);
    } finally {
      requestInFlightRef.current = false;
      if (isInitialLoad) {
        hasLoadedRef.current = true;
        setLoading(false);
      }
    }
  }, [token]);

  useEffect(() => {
    fetchUsers();

    const refreshInterval = window.setInterval(fetchUsers, 10000);
    return () => clearInterval(refreshInterval);
  }, [fetchUsers]);

  return { users, loading, error, fetchUsers };
};
