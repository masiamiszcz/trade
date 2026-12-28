import React from 'react';
import { TwoFactorManagementPanel } from '../components/shared/2FA/TwoFactorManagementPanel';
import { authService } from '../services/AuthenticationService';
import './AccountPage.css';

const getUserTwoFactorStatus = async () => {
  const status = await authService.userGet2FAStatus();
  return {
    twoFactorEnabled: status.twoFactorEnabled,
    remainingBackupCodes: status.remainingBackupCodes ?? 0,
  };
};

export const AccountPage: React.FC = () => {
  return (
    <div className="account-page">
      <div id="account-security" className="account-security-container">
        <TwoFactorManagementPanel
          title="Bezpieczeństwo konta"
          getStatus={getUserTwoFactorStatus}
          beginReplacement={(code) => authService.userSetup2FAInitial({ code })}
          confirmReplacement={(sessionId, code) =>
            authService.userSetup2FAEnable({ sessionId, code })}
          regenerateBackupCodes={(code) => authService.userRegenerateBackupCodes({ code })}
        />
      </div>
    </div>
  );
};
