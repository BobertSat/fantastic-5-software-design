import { describe, expect, it } from 'vitest';
import { iban, money, parseAmount, percent } from './format';

describe('format', () => {
  it('formats money, percentages and IBANs', () => {
    expect(money(1234.5, 'EUR')).toBe('€1,234.50');
    expect(percent(3.456)).toBe('+3.46%');
    expect(percent(0)).toBe('0.00%');
    expect(percent(-1)).toBe('-1.00%');
    expect(iban('LT12 1000011101001000')).toBe('LT12 1000 0111 0100 1000');
  });

  it.each([
    ['25', 25],
    [' 25.5 ', 25.5],
    ['25,50', 25.5],
    ['0.01', 0.01],
  ])('reads the amount "%s"', (text, amount) => expect(parseAmount(text)).toBe(amount));

  it.each(['', '1 000', '1,000.50', '1.234,56', '12abc', '0', '0.00', '-5', '2.345'])('refuses the amount "%s"', (text) =>
    expect(parseAmount(text)).toBeNull());
});
