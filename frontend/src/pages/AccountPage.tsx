import React, { useState } from 'react';
import { AccountManagementPanel } from '../components/user/AccountManagementPanel';
import { TransactionHistory } from '../components/user/TransactionHistory';
import './AccountPage.css';

export const AccountPage: React.FC = () => {
  const [historyRefreshKey, setHistoryRefreshKey] = useState(0);

  return (
    <div className="account-page">
      <div className="account-container">
        <div className="account-card-section">
          <AccountManagementPanel onActivity={() => setHistoryRefreshKey((key) => key + 1)} />
        </div>

        <div className="transaction-section">
          <h2>Historia Transakcji</h2>
          <TransactionHistory refreshKey={historyRefreshKey} />
        </div>
      </div>
    </div>
  );
};
