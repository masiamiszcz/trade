import React, { useEffect, useState } from 'react';
import { Link, useLocation, useNavigate } from 'react-router-dom';
import { authService } from '../services/AuthenticationService';
import { useAuth } from '../hooks/useAuth';

export const UserConfirmEmailPage: React.FC = () => {
  const navigate = useNavigate();
  const location = useLocation();
  const auth = useAuth();
  const [token] = useState(() => new URLSearchParams(location.hash.slice(1)).get('token') ?? '');
  const [loading, setLoading] = useState(false);
  const [error, setError] = useState('');

  useEffect(() => {
    if (location.hash) {
      navigate({
        pathname: location.pathname,
        search: location.search,
        hash: '',
      }, { replace: true, state: location.state });
    }
  }, [location, navigate]);

  const handleConfirm = async () => {
    if (!token) {
      setError('Brakuje tokenu potwierdzającego. Otwórz ponownie link z wiadomości.');
      return;
    }

    setError('');
    setLoading(true);
    try {
      const response = await authService.userConfirmRegistrationEmail(token);
      if (!response.token || !response.sessionId || !response.qrCodeDataUrl || !response.manualKey) {
        throw new Error('Nie udało się rozpocząć konfiguracji 2FA. Spróbuj ponownie.');
      }

      auth.setTempSession(response.token, response.sessionId);
      navigate('/register/2fa-setup', {
        state: {
          qrCodeDataUrl: response.qrCodeDataUrl,
          manualKey: response.manualKey,
          message: response.message,
        },
        replace: true,
      });
    } catch (verificationError) {
      setError(
        verificationError instanceof Error
          ? verificationError.message
          : 'Nie udało się potwierdzić adresu e-mail.',
      );
    } finally {
      setLoading(false);
    }
  };

  return (
    <div className="auth-page">
      <div className="auth-card">
        <h1>Potwierdź adres e-mail</h1>
        <p className="auth-subtitle">
          Po potwierdzeniu przejdziesz bezpośrednio do konfiguracji 2FA.
        </p>
        {error && <div className="error-message" role="alert">{error}</div>}
        <button
          type="button"
          className="btn-primary"
          onClick={handleConfirm}
          disabled={loading || !token}
        >
          {loading ? 'Potwierdzanie...' : 'Potwierdź adres e-mail'}
        </button>
        {!token && <Link to="/register" className="link">Wróć do rejestracji</Link>}
      </div>
    </div>
  );
};
