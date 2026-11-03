import React, { useState } from 'react';
import { PortfolioPanel } from '../components/crypto/PortfolioPanel';
import { TransactionHistory } from '../components/crypto/TransactionHistory';
import { AccountManagementPanel } from '../components/user/AccountManagementPanel';
import { TransactionHistory as UserTransactionHistory } from '../components/user/TransactionHistory';
import './AccountWithPortfolioPage.css';

export const AccountWithPortfolioPage: React.FC = () => {
  const [activeTab, setActiveTab] = useState<'portfolio' | 'account'>('account');
  const [historyRefreshKey, setHistoryRefreshKey] = useState(0);

  return (
    <div className="account-portfolio-page">
      {/* Secondary Navbar */}
      <nav className="portfolio-navbar">
        <div className="navbar-left">
          <button
            className={`navbar-btn ${activeTab === 'portfolio' ? 'active' : ''}`}
            onClick={() => setActiveTab('portfolio')}
          >
            <span className="navbar-icon">📊</span>
            AKTYWA
          </button>
        </div>
        <div className="navbar-right">
          <button
            className={`navbar-btn ${activeTab === 'account' ? 'active' : ''}`}
            onClick={() => setActiveTab('account')}
          >
            <span className="navbar-icon">💳</span>
            KONTA
          </button>
        </div>
      </nav>

      {/* Content Split */}
      <div className="content-container">
        {/* Left Section - Portfolio */}
        {activeTab === 'portfolio' && (
          <div className="content-section portfolio-section">
            <div className="section-header">
              <h2>Portfel Aktywów</h2>
              <p>Zarządzaj swoimi holdowniami kryptowalut</p>
            </div>
            <PortfolioPanel onRefresh={() => console.log('Portfolio refreshed')} />
            <div className="portfolio-history">
              <h3>Historia Transakcji</h3>
              <TransactionHistory limit={50} />
            </div>
          </div>
        )}

        {/* Right Section - Account */}
        {activeTab === 'account' && (
          <div className="content-section account-section">
            <div className="section-header">
              <h2>Twoje Konto</h2>
              <p>Informacje o koncie i historii transakcji</p>
            </div>

            <AccountManagementPanel onActivity={() => setHistoryRefreshKey((key) => key + 1)} />

            {/* Transaction History */}
            <div className="transaction-history-section">
              <h3>Historia Transakcji</h3>
              <UserTransactionHistory refreshKey={historyRefreshKey} />
            </div>
          </div>
        )}
      </div>
    </div>
  );
};
