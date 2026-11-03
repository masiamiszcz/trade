import { API_CONFIG } from '../config/apiConfig';
import { httpClient } from './http/HttpClient';

export type CfdPositionDirection = 'Long' | 'Short';

export interface CfdTradingSpecificationDto {
  symbol: string;
  quoteCurrency: string;
  accountCurrency: string;
  contractSize: number;
  minimumLeverage: number;
  maximumLeverage: number;
  quoteToAccountRate: number;
}

export interface CfdPositionDto {
  id: string;
  symbol: string;
  direction: CfdPositionDirection;
  status: string;
  quantity: number;
  contractSize: number;
  leverage: number;
  entryPrice: number;
  closePrice: number | null;
  notionalValue: number;
  reservedMargin: number;
  realizedPnl: number | null;
  quoteCurrency: string;
  currency: string;
  openedAtUtc: string;
  closedAtUtc: string | null;
}

export interface CfdTransactionDto {
  id: string;
  positionId: string;
  symbol: string;
  type: string;
  direction: CfdPositionDirection;
  quantity: number;
  executionPrice: number;
  leverage: number;
  notionalValue: number;
  marginAmount: number;
  realizedPnl: number;
  quoteCurrency: string;
  currency: string;
  createdAtUtc: string;
}

export interface CfdTransactionsPage {
  items: CfdTransactionDto[];
  total: number;
  limit: number;
  offset: number;
}

class CfdTradingService {
  getSpecification(symbol: string): Promise<CfdTradingSpecificationDto> {
    return httpClient.fetch({
      url: API_CONFIG.endpoints.cfdTrading.specification(symbol),
      method: 'GET',
    });
  }

  getPositions(openOnly = true): Promise<CfdPositionDto[]> {
    const params = new URLSearchParams({ openOnly: String(openOnly) });
    return httpClient.fetch({
      url: `${API_CONFIG.endpoints.cfdTrading.positions}?${params.toString()}`,
      method: 'GET',
    });
  }

  getTransactions(limit = 10, offset = 0): Promise<CfdTransactionsPage> {
    const params = new URLSearchParams({ limit: String(limit), offset: String(offset) });
    return httpClient.fetch({
      url: `${API_CONFIG.endpoints.cfdTrading.transactions}?${params.toString()}`,
      method: 'GET',
    });
  }

  openPosition(request: {
    symbol: string;
    direction: CfdPositionDirection;
    quantity: number;
    leverage: number;
    requestedPrice: number;
  }): Promise<CfdPositionDto> {
    return httpClient.fetch({
      url: API_CONFIG.endpoints.cfdTrading.positions,
      method: 'POST',
      body: JSON.stringify(request),
    });
  }

  closePosition(id: string, requestedPrice: number): Promise<CfdPositionDto> {
    return httpClient.fetch({
      url: API_CONFIG.endpoints.cfdTrading.closePosition(id),
      method: 'POST',
      body: JSON.stringify({ requestedPrice }),
    });
  }
}

export const cfdTradingService = new CfdTradingService();
