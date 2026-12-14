import type { ApprovalResult, LeasingContract, Vehicle } from '../api/leasing';
import type { AccountView } from '../api/types';

// The backend's seeded catalog and its spec example: Audi Q4, 36 months, 20,000 km, Full Kasko, EUR 5,620 down.

export const audi: Vehicle = {
  id: 'veh-audi',
  model: 'Audi Q4 45 e-tron',
  vin: 'WAUZZZF40RA000001',
  price: 56200,
  stock: 3,
  dealerName: 'Audi Vilnius',
};

export const porsche: Vehicle = { id: 'veh-porsche', model: 'Porsche Taycan 4S', vin: 'WP0ZZZY1ZRS000003', price: 120000, stock: 2, dealerName: 'Porsche Vilnius' };

export const vw: Vehicle = { id: 'veh-vw', model: 'Volkswagen ID.4', vin: 'WVGZZZE2ZRP000004', price: 45500, stock: 0, dealerName: 'VW Vilnius' };

export const vehicles = [audi, porsche, vw];

export const checking: AccountView = {
  id: 'acc-eur',
  iban: 'LT121000011101001000',
  currency: 'EUR',
  type: 'Individual',
  balance: 10000,
  availableBalance: 10000,
  status: 'Active',
};

export const vaultAccount: AccountView = { ...checking, id: 'acc-vault', iban: 'LT991000011101009999', type: 'Group' };

export const usdAccount: AccountView = { ...checking, id: 'acc-usd', iban: 'LT441000011101004444', currency: 'USD' };

export const leaseId = 'lsg-1';

export const draft: LeasingContract = {
  id: leaseId,
  vehicleId: audi.id,
  accountId: checking.id,
  status: 'Draft',
  termMonths: 36,
  annualKm: 20000,
  vehiclePrice: 56200,
  downPayment: 5620,
  residualValue: 28100,
  insurance: 'FullKasko',
  extendedWarranty: false,
  travelCoverage: false,
  insuranceMonthlyPrice: 45,
  monthlyFee: 428.42,
  paymentsMade: 0,
  nextBillingDate: null,
  rejectionReason: null,
  failedCheck: null,
  createdAt: '2026-11-29T09:00:00Z',
};

export const active: LeasingContract = { ...draft, status: 'Active', paymentsMade: 1, nextBillingDate: '2026-12-29' };

export const approvedResult: ApprovalResult = {
  id: leaseId,
  status: 'Active',
  monthlyFee: 428.42,
  nextBillingDate: '2026-12-29',
  rejectionReason: null,
  failedCheck: null,
};
