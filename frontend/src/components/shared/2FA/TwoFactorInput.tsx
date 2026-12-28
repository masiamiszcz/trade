import React, { useState, useRef, useEffect } from 'react';

interface TwoFactorInputProps {
  onCodeSubmit: (code: string) => void;
  isLoading: boolean;
  error?: string;
  label?: string;
  placeholder?: string;
  maxLength?: number;
  allowBackupCode?: boolean;
}

export const TwoFactorInput: React.FC<TwoFactorInputProps> = ({
  onCodeSubmit,
  isLoading,
  error,
  label = 'Kod z Authenticator\'a',
  placeholder = '000000',
  maxLength = 6,
  allowBackupCode = false,
}) => {
  const [code, setCode] = useState('');
  const [entryMode, setEntryMode] = useState<'totp' | 'backup'>('totp');
  const [displayError, setDisplayError] = useState<string>('');
  const inputRef = useRef<HTMLInputElement>(null);
  const activeMaxLength = entryMode === 'backup' ? 8 : maxLength;

  const normalizeInput = (value: string) => entryMode === 'backup'
    ? value.toUpperCase().replace(/[^ABCDEFGHJKMNPQRSTUVWXYZ2-9]/g, '').slice(0, activeMaxLength)
    : value.replace(/\D/g, '').slice(0, activeMaxLength);

  useEffect(() => {
    setDisplayError(error || '');
  }, [error]);

  const handleChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    const value = normalizeInput(e.target.value);
    setCode(value);
    setDisplayError('');

    // Auto-submit gdy wpiszemy 6 cyfr
    if (value.length === activeMaxLength) {
      setTimeout(() => onCodeSubmit(value), 100);
    }
  };

  const handleKeyDown = (e: React.KeyboardEvent<HTMLInputElement>) => {
    if (e.key === 'Enter' && code.length === activeMaxLength) {
      onCodeSubmit(code);
    }
  };

  const handlePaste = (e: React.ClipboardEvent<HTMLInputElement>) => {
    const pastedText = normalizeInput(e.clipboardData.getData('text'));
    if (pastedText.length === activeMaxLength) {
      setCode(pastedText);
      setTimeout(() => onCodeSubmit(pastedText), 100);
    }
  };

  const handleSubmit = (e: React.FormEvent) => {
    e.preventDefault();
    if (code.length === activeMaxLength) {
      onCodeSubmit(code);
    } else {
      setDisplayError('Wpisz kompletny kod');
    }
  };

  return (
    <form onSubmit={handleSubmit} className="two-factor-form">
      <div className="form-group">
        <label htmlFor="2fa-code" className="form-label">
          {label}
        </label>
        <div className="code-input-wrapper">
          <input
            ref={inputRef}
            id="2fa-code"
            type="text"
            inputMode={entryMode === 'totp' ? 'numeric' : 'text'}
            value={code}
            onChange={handleChange}
            onKeyDown={handleKeyDown}
            onPaste={handlePaste}
            placeholder={entryMode === 'totp' ? placeholder : 'ABCD2345'}
            maxLength={activeMaxLength}
            autoCapitalize="characters"
            disabled={isLoading}
            className={`code-input ${displayError ? 'error' : ''} ${code.length === activeMaxLength ? 'complete' : ''}`}
            autoComplete="off"
            autoFocus
          />
          <div className="code-indicator">
            <span className="code-counter">{code.length}/{activeMaxLength}</span>
          </div>
        </div>

        {displayError && (
          <div className="form-error">
            <span>❌ {displayError}</span>
          </div>
        )}

        <button
          type="submit"
          disabled={code.length !== activeMaxLength || isLoading}
          className="btn-primary btn-verify"
        >
          {isLoading ? 'Weryfikowanie...' : 'Weryfikuj'}
        </button>
      </div>

      {allowBackupCode && (
        <button
          type="button"
          className="btn-link"
          onClick={() => {
            setCode('');
            setDisplayError('');
            setEntryMode((mode) => mode === 'totp' ? 'backup' : 'totp');
          }}
          disabled={isLoading}
        >
          {entryMode === 'totp' ? 'Użyj kodu zapasowego' : 'Użyj kodu z Authenticatora'}
        </button>
      )}
      <div className="help-text">
        <p>{entryMode === 'totp'
          ? `💡 Wpisz ${maxLength}-cyfrowy kod z Authenticatora`
          : '💡 Wpisz jeden z 8-znakowych kodów zapasowych'}</p>
      </div>
    </form>
  );
};
