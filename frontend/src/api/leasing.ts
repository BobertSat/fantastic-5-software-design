// Leasing API (SCR-11 to SCR-14, ADR-L004). Types mirror EuroGlobe.Api.Controllers.Leasing DTOs; enums are their
// names, money is EUR, dates without time are "yyyy-MM-dd".
// Kept apart from types.ts/endpoints.ts so leasing screens don't conflict with other modules' changes.
import { apiRequest } from './client';

export type LeasingState = 'Draft' | 'Active' | 'Rejected' | 'Closed';
export type BaseInsurance = 'FullKasko' | 'Franchise';
/** The facade's checks in the order it runs them (SCR-13); it stops at the first that fails. */
export type ApprovalCheck = 'Balance' | 'Insurance' | 'Dealer';

// VehicleResponse
export interface Vehicle {
  id: string;
  model: string;
  vin: string;
  price: number;
  stock: number;
  dealerName: string;
}

// CreateLeasingRequest
export interface CreateLeaseRequest {
  vehicleId: string;
  accountId: string;
  termMonths: number;
  annualKm: number;
  downPayment: number;
  insurance: BaseInsurance;
  extendedWarranty: boolean;
  travelCoverage: boolean;
}

// LeasingContractResponse
export interface LeasingContract {
  id: string;
  vehicleId: string;
  accountId: string;
  status: LeasingState;
  termMonths: number;
  annualKm: number;
  vehiclePrice: number;
  downPayment: number;
  residualValue: number;
  insurance: BaseInsurance;
  extendedWarranty: boolean;
  travelCoverage: boolean;
  insuranceMonthlyPrice: number;
  monthlyFee: number;
  paymentsMade: number;
  nextBillingDate: string | null;
  rejectionReason: string | null;
  /** Which check refused a Rejected contract; absent from an API that predates it, null when unknown. */
  failedCheck?: ApprovalCheck | null;
  createdAt: string;
}

// ApprovalResponse
export interface ApprovalResult {
  id: string;
  status: LeasingState;
  monthlyFee: number;
  nextBillingDate: string | null;
  rejectionReason: string | null;
  failedCheck?: ApprovalCheck | null;
}

const base = '/api/leasing';

export const getVehicles = () => apiRequest<Vehicle[]>('GET', `${base}/vehicles`);

export const createLease = (request: CreateLeaseRequest) => apiRequest<LeasingContract>('POST', base, request);

export const approveLease = (id: string, totpCode: string) => apiRequest<ApprovalResult>('POST', `${base}/${id}/approve`, { totpCode });

export const getLeases = () => apiRequest<LeasingContract[]>('GET', base);

export const getLease = (id: string) => apiRequest<LeasingContract>('GET', `${base}/${id}`);
