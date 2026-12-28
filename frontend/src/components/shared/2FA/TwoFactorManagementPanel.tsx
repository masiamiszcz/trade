import React, { useCallback, useEffect, useState } from 'react';
import { BackupCodesModal } from './BackupCodesModal';
import { QRCodeDisplay } from './QRCodeDisplay';
import { TwoFactorInput } from './TwoFactorInput';
import './TwoFactorManagementPanel.css';

interface TwoFactorStatus {
  twoFactorEnabled: boolean;
  remainingBackupCodes: number;
}

interface SetupResponse {
  qrCodeDataUrl: string;
  manualKey: string;
  sessionId: string;
}

interface CompleteResponse {
  backupCodes: string[];
  message: string;
}

interface TwoFactorManagementPanelProps {
  title: string;
  getStatus: () => Promise<TwoFactorStatus>;
  beginReplacement: (code: string) => Promise<SetupResponse>;
  confirmReplacement: (sessionId: string, code: string) => Promise<CompleteResponse>;
  regenerateBackupCodes: (code: string) => Promise<CompleteResponse>;
}

type PanelStep = 'idle' | 'reauth-replacement' | 'confirm-replacement' | 'regenerate-codes' | 'show-codes';

export const TwoFactorManagementPanel: React.FC<TwoFactorManagementPanelProps> = ({
  title,
  getStatus,
  beginReplacement,
  confirmReplacement,
  regenerateBackupCodes,
}) => {
  const [status, setStatus] = useState<TwoFactorStatus | null>(null);
  const [step, setStep] = useState<PanelStep>('idle');
  const [setup, setSetup] = useState<SetupResponse | null>(null);
  const [backupCodes, setBackupCodes] = useState<string[]>([]);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [error, setError] = useState('');
  const [notice, setNotice] = useState('');

  const refreshStatus = useCallback(async () => {
    setLoading(true);
    setError('');
    try {
      setStatus(await getStatus());
    } catch (statusError: unknown) {
      setError(statusError instanceof Error ? statusError.message : 'Nie udało się pobrać stanu 2FA.');
    } finally {
      setLoading(false);
    }
  }, [getStatus]);

  useEffect(() => {
    void refreshStatus();
  }, [refreshStatus]);

  const cancelOperation = () => {
    setStep('idle');
    setSetup(null);
    setError('');
    setNotice('');
  };

  const handleBeginReplacement = async (code: string) => {
    setSaving(true);
    setError('');
    try {
      setSetup(await beginReplacement(code));
      setStep('confirm-replacement');
    } catch (operationError: unknown) {
      setError(operationError instanceof Error ? operationError.message : 'Nie udało się rozpocząć wymiany Authenticatora.');
    } finally {
      setSaving(false);
    }
  };

  const handleConfirmReplacement = async (code: string) => {
    if (!setup) return;
    setSaving(true);
    setError('');
    try {
      const result = await confirmReplacement(setup.sessionId, code);
      setBackupCodes(result.backupCodes);
      setNotice(result.message);
      setStep('show-codes');
      setSetup(null);
      await refreshStatus();
    } catch (operationError: unknown) {
      setError(operationError instanceof Error ? operationError.message : 'Nie udało się potwierdzić Authenticatora.');
    } finally {
      setSaving(false);
    }
  };

  const handleRegenerateCodes = async (code: string) => {
    setSaving(true);
    setError('');
    try {
      const result = await regenerateBackupCodes(code);
      setBackupCodes(result.backupCodes);
      setNotice(result.message);
      setStep('show-codes');
      await refreshStatus();
    } catch (operationError: unknown) {
      setError(operationError instanceof Error ? operationError.message : 'Nie udało się wygenerować kodów.');
    } finally {
      setSaving(false);
    }
  };

  return (
    <section className="two-factor-management" aria-label={title}>
      <header className="two-factor-management-header">
        <div>
          <h2>{title}</h2>
          <p>Zarządzaj Authenticator'em i jednorazowymi kodami odzyskiwania.</p>
        </div>
        <button type="button" className="two-factor-refresh" onClick={() => void refreshStatus()} disabled={loading || saving}>
          Odśwież
        </button>
      </header>

      {loading ? (
        <p role="status">Ładowanie zabezpieczeń…</p>
      ) : status ? (
        <>
          <p className="two-factor-status">
            2FA: <strong>{status.twoFactorEnabled ? 'Włączone' : 'Wyłączone'}</strong>
            {status.twoFactorEnabled && <> · Pozostałe kody zapasowe: <strong>{status.remainingBackupCodes}</strong></>}
          </p>

          {!status.twoFactorEnabled ? (
            <p className="two-factor-note">
              Konfiguracja 2FA jest dostępna po włączeniu wymaganej metody uwierzytelniania. Wyłączanie 2FA nie jest obsługiwane w tym panelu.
            </p>
          ) : step === 'idle' ? (
            <div className="two-factor-management-actions">
              <button type="button" onClick={() => { setError(''); setStep('reauth-replacement'); }}>
                Wymień Authenticator
              </button>
              <button type="button" className="secondary" onClick={() => { setError(''); setStep('regenerate-codes'); }}>
                Wygeneruj nowe kody zapasowe
              </button>
            </div>
          ) : null}
        </>
      ) : null}

      {error && <p className="two-factor-feedback error" role="alert">{error}</p>}
      {notice && step !== 'show-codes' && <p className="two-factor-feedback success" role="status">{notice}</p>}

      {step === 'reauth-replacement' && (
        <div className="two-factor-operation">
          <h3>Potwierdź wymianę</h3>
          <p>Wpisz aktualny kod z Authenticatora albo niewykorzystany kod zapasowy.</p>
          <TwoFactorInput onCodeSubmit={(code) => void handleBeginReplacement(code)} isLoading={saving} allowBackupCode />
          <button type="button" className="secondary" onClick={cancelOperation} disabled={saving}>Anuluj</button>
        </div>
      )}

      {step === 'confirm-replacement' && setup && (
        <div className="two-factor-operation">
          <h3>Skonfiguruj nowe urządzenie</h3>
          <p>Dotychczasowy Authenticator pozostaje aktywny do czasu potwierdzenia nowego kodu.</p>
          <QRCodeDisplay manualKey={setup.manualKey} showManualKey={false} onToggleManualKey={() => undefined} />
          <TwoFactorInput
            onCodeSubmit={(code) => void handleConfirmReplacement(code)}
            isLoading={saving}
            label="Kod z nowego Authenticatora"
          />
          <button type="button" className="secondary" onClick={cancelOperation} disabled={saving}>Anuluj</button>
        </div>
      )}

      {step === 'regenerate-codes' && (
        <div className="two-factor-operation">
          <h3>Wygeneruj nowe kody zapasowe</h3>
          <p>Wszystkie obecne kody zostaną unieważnione. Potwierdź kodem Authenticatora lub niewykorzystanym kodem zapasowym.</p>
          <TwoFactorInput onCodeSubmit={(code) => void handleRegenerateCodes(code)} isLoading={saving} allowBackupCode />
          <button type="button" className="secondary" onClick={cancelOperation} disabled={saving}>Anuluj</button>
        </div>
      )}

      {step === 'show-codes' && (
        <BackupCodesModal
          backupCodes={backupCodes}
          isOpen
          onConfirm={() => {
            setBackupCodes([]);
            setNotice('');
            setStep('idle');
          }}
        />
      )}
    </section>
  );
};
