import { describe, expect, it } from 'vitest';
import { iban, money, percent } from './format';

describe('format', () => {
  it('formats money, percentages and IBANs', () => {
    expect(money(1234.5, 'EUR')).toBe('€1,234.50');
    expect(percent(3.456)).toBe('+3.46%');
    expect(percent(0)).toBe('0.00%');
    expect(percent(-1)).toBe('-1.00%');
    expect(iban('LT12 1000011101001000')).toBe('LT12 1000 0111 0100 1000');
  });
});
