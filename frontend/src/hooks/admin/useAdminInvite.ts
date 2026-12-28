import { useState, useCallback } from 'react';
import { httpClient } from '../../services/http/HttpClient';
import { ApiError } from '../../services/http/ApiError';
import { API_CONFIG } from '../../config/apiConfig';
import { useAdminAuth } from './useAdminAuth';
import type { AdminInvitationResponse } from '../../types/adminAuth';

export const useAdminInvite = () => {
  const { token } = useAdminAuth();
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [successMessage, setSuccessMessage] = useState<string | null>(null);
  const [canResend, setCanResend] = useState(false);

  const inviteAdmin = useCallback(
    async (
      email: string,
      firstName: string,
      lastName: string,
      resendExisting = false
    ): Promise<AdminInvitationResponse | null> => {
      if (!token) {
        setError('Nie jesteś zalogowany');
        setCanResend(false);
        return null;
      }

      setLoading(true);
      setError(null);
      setSuccessMessage(null);
      setCanResend(false);

      try {
        const data = await httpClient.fetch<AdminInvitationResponse>({
          url: API_CONFIG.endpoints.adminAuth.invite,
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            email,
            firstName,
            lastName,
            resendExisting
          })
        });
        
        setSuccessMessage(data.message);
        return data;
      } catch (err) {
        const errorMessage = err instanceof Error ? err.message : 'Błąd sieciowy';
        setError(errorMessage);
        const errorDetails = err instanceof ApiError ? err.details : null;
        const errorCode =
          typeof errorDetails === 'object' &&
          errorDetails !== null &&
          'errorCode' in errorDetails
            ? errorDetails.errorCode
            : null;
        setCanResend(
          err instanceof ApiError &&
          err.status === 409 &&
          errorCode === 'ACTIVE_INVITATION_EXISTS'
        );
        console.error('Admin invitation error:', err);
        return null;
      } finally {
        setLoading(false);
      }
    },
    [token]
  );

  return { inviteAdmin, loading, error, successMessage, canResend };
};
