import { describe, expect, it } from 'vitest';
import { ApiError } from '../../api/client';
import { checking, usdAccount, vaultAccount } from '../../test/leasingFixtures';
import { coverLabel, day, km, leasingError, parseDownPayment, payingAccounts } from './leasingFormat';

describe('leasing formatting', () => {
  it('formats kilometres and dates', () => {
    expect(km(20000)).toBe('20,000 km');
    expect(day('2026-12-29')).toBe('29 Dec 2026');
  });

  it('names the insurance with its add-ons', () => {
    expect(coverLabel({ insurance: 'FullKasko', extendedWarranty: false, travelCoverage: false })).toBe('Full Kasko');
    expect(coverLabel({ insurance: 'Franchise', extendedWarranty: true, travelCoverage: true })).toBe('Franchise + extended warranty + travel coverage');
  });

  it('accepts 0 and up to two decimals as a down payment', () => {
    expect(parseDownPayment('0')).toBe(0);
    expect(parseDownPayment(' 5620,5 ')).toBe(5620.5);
    expect(parseDownPayment('5620.123')).toBeNull();
    expect(parseDownPayment('-1')).toBeNull();
    expect(parseDownPayment('')).toBeNull();
  });

  it("pays only from the customer's own active EUR accounts", () => {
    expect(payingAccounts([vaultAccount, usdAccount, { ...checking, status: 'Blocked' }, checking])).toEqual([checking]);
  });

  it('uses a readable text for known codes and the API message otherwise', () => {
    expect(leasingError(new ApiError(422, 'INSUFFICIENT_FUNDS', 'raw'))).toMatch(/isn't enough money/);
    expect(leasingError(new ApiError(422, 'SOMETHING_NEW', 'The API says why.'))).toBe('The API says why.');
    expect(leasingError(new TypeError('Failed to fetch'))).toBe('Cannot reach the server. Is the API running?');
  });
});
