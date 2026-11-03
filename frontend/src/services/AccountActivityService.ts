import { API_CONFIG } from '../config/apiConfig';
import { httpClient } from './http/HttpClient';
import { AccountDto } from '../types';

export interface AccountActivityDto {
  id: string;
  accountId: string;
  accountNumber: string;
  accountName: string;
  activityType: string;
  instrumentSymbol: string | null;
  description: string;
  amount: number;
  currency: string;
  balanceAfter: number;
  createdAtUtc: string;
  status: string;
}

export interface AccountActivityPage {
  items: AccountActivityDto[];
  total: number;
  limit: number;
  offset: number;
}

export interface AccountTransferQuote {
  fromAccountId: string;
  fromAccountNumber: string;
  fromCurrency: string;
  toAccountId: string;
  toAccountNumber: string;
  toCurrency: string;
  sourceAmount: number;
  destinationAmount: number;
  exchangeRate: number;
  expiresAtUtc: string;
}

export interface AccountTransferRequest {
  fromAccountId: string;
  toAccountId: string;
  amount: number;
  quotedDestinationAmount: number;
  quotedExchangeRate: number;
  quoteExpiresAtUtc: string;
  description?: string;
}

export interface CreateSubaccountRequest {
  name: string;
  pillar: 'Stocks' | 'Crypto' | 'Cfd';
  currency: string;
}

class AccountActivityService {
  async getAccounts(): Promise<AccountDto[]> {
    return httpClient.fetch<AccountDto[]>({
      url: API_CONFIG.endpoints.account.profile,
      method: 'GET',
    });
  }

  async getHistory(limit = 20, offset = 0): Promise<AccountActivityPage> {
    const params = new URLSearchParams({ limit: String(limit), offset: String(offset) });
    return httpClient.fetch<AccountActivityPage>({
      url: `${API_CONFIG.endpoints.account.history}?${params.toString()}`,
      method: 'GET',
    });
  }

  async createSubaccount(request: CreateSubaccountRequest): Promise<AccountDto> {
    return httpClient.fetch<AccountDto>({
      url: API_CONFIG.endpoints.account.subaccounts,
      method: 'POST',
      body: JSON.stringify(request),
    });
  }

  async deposit(accountId: string, amount: number, description?: string): Promise<AccountActivityDto> {
    return httpClient.fetch<AccountActivityDto>({
      url: API_CONFIG.endpoints.account.deposit(accountId),
      method: 'POST',
      body: JSON.stringify({ amount, description }),
    });
  }

  async withdraw(accountId: string, amount: number, description?: string): Promise<AccountActivityDto> {
    return httpClient.fetch<AccountActivityDto>({
      url: API_CONFIG.endpoints.account.withdraw(accountId),
      method: 'POST',
      body: JSON.stringify({ amount, description }),
    });
  }

  async getTransferQuote(
    fromAccountId: string,
    toAccountId: string,
    amount: number
  ): Promise<AccountTransferQuote> {
    return httpClient.fetch<AccountTransferQuote>({
      url: API_CONFIG.endpoints.account.transferQuote,
      method: 'POST',
      body: JSON.stringify({ fromAccountId, toAccountId, amount }),
    });
  }

  async transfer(request: AccountTransferRequest): Promise<void> {
    await httpClient.fetch({
      url: API_CONFIG.endpoints.account.transfers,
      method: 'POST',
      body: JSON.stringify(request),
    });
  }
}

export const accountActivityService = new AccountActivityService();
