import React, { useEffect, useState } from 'react';
import { Column, DataTable } from '../common/DataTable';
import { useTransactions, Transaction } from '../../hooks/useTransactions';
import './TransactionHistory.css';

export const TransactionHistory: React.FC<{ refreshKey?: number }> = ({ refreshKey = 0 }) => {
  const [currentPage, setCurrentPage] = useState(1);
  const { transactions, loading, error, total } = useTransactions(20, currentPage, refreshKey);

  useEffect(() => {
    setCurrentPage(1);
  }, [refreshKey]);

  const columns: Column<Transaction>[] = [
    {
      key: 'createdAtUtc',
      label: 'Data',
      width: '12%',
      render: (value: string) => {
        const date = new Date(value);
        return date.toLocaleString('pl-PL');
      },
    },
    {
      key: 'type',
      label: 'Typ',
      width: '13%',
      render: (value: string) => {
        const typeLabel: Record<string, string> = {
          OpeningBalance: 'Saldo początkowe',
          Deposit: 'Wpłata symulowana',
          Withdrawal: 'Wypłata symulowana',
          TransferIn: 'Przelew przychodzący',
          TransferOut: 'Przelew wychodzący',
          CryptoBuy: 'Kupno krypto',
          CryptoSell: 'Sprzedaż krypto',
          CfdOpen: 'Otwarcie CFD',
          CfdClose: 'Zamknięcie CFD',
        };
        return typeLabel[value] || value;
      },
    },
    {
      key: 'accountNumber',
      label: 'Konto',
      width: '12%',
      render: (_value: string, item: Transaction) => item.accountName || item.accountNumber,
    },
    {
      key: 'instrumentSymbol',
      label: 'Instrument',
      width: '9%',
      render: (value: string | null) => value || '—',
    },
    {
      key: 'description',
      label: 'Opis',
      width: '22%',
    },
    {
      key: 'amount',
      label: 'Kwota',
      width: '10%',
      render: (value: number, item: Transaction) => {
        const isPositive = value >= 0;
        return (
          <span className={`amount ${isPositive ? 'positive' : 'negative'}`}>
            {isPositive ? '+' : ''}{value.toLocaleString('pl-PL', {
              minimumFractionDigits: 2,
              maximumFractionDigits: 2,
            })} {item.currency}
          </span>
        );
      },
    },
    {
      key: 'status',
      label: 'Status',
      width: '10%',
      render: (value: string) => {
        const statusLabel: Record<string, string> = {
          Completed: 'Ukończona',
        };
        return (
          <span className={`status-badge status-${value.toLowerCase()}`}>
            {statusLabel[value] || value}
          </span>
        );
      },
    },
    {
      key: 'balanceAfter',
      label: 'Saldo po operacji',
      width: '12%',
      render: (value: number, item: Transaction) => `${value.toLocaleString('pl-PL', {
        minimumFractionDigits: 2,
        maximumFractionDigits: 2,
      })} ${item.currency}`,
    },
  ];

  const handlePageChange = (newPage: number) => {
    setCurrentPage(newPage);
  };

  const pageCount = Math.ceil(total / 20);

  return (
    <div className="transaction-history-container">
      <div className="transaction-history-header">
        <h2>Historia Transakcji</h2>
        <p className="transaction-count">Razem: {total} transakcji</p>
      </div>

      {error && <div className="error-message">{error}</div>}

      <div className="transaction-table-wrapper">
        <DataTable
          columns={columns}
          data={transactions}
          keyExtractor={(item) => item.id}
          loading={loading}
          emptyMessage="Brak transakcji"
        />
      </div>

      {pageCount > 1 && (
        <div className="transaction-pagination">
          <button
            onClick={() => handlePageChange(currentPage - 1)}
            disabled={currentPage === 1}
            className="pagination-btn"
          >
            ← Poprzednia
          </button>

          <div className="pagination-info">
            Strona {currentPage} z {pageCount}
          </div>

          <button
            onClick={() => handlePageChange(currentPage + 1)}
            disabled={currentPage === pageCount}
            className="pagination-btn"
          >
            Następna →
          </button>
        </div>
      )}
    </div>
  );
};
