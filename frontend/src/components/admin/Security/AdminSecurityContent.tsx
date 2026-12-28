import React from 'react';
import { TwoFactorManagementPanel } from '../../shared/2FA/TwoFactorManagementPanel';
import { authService } from '../../../services/AuthenticationService';

export const AdminSecurityContent: React.FC = () => (
  <TwoFactorManagementPanel
    title="Bezpieczeństwo administratora"
    getStatus={() => authService.adminGetTwoFactorStatus()}
    beginReplacement={(code) => authService.adminBeginAuthenticatorReplacement({ code })}
    confirmReplacement={(sessionId, code) =>
      authService.adminConfirmAuthenticatorReplacement({ sessionId, code })}
    regenerateBackupCodes={(code) => authService.adminRegenerateBackupCodes({ code })}
  />
);
