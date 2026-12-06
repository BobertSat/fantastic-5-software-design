import { describe, expect, it } from 'vitest';
import { day, parseAmount, rate, rateLabel, ratio, term } from './mortgageFormat';

describe('mortgage formatting', () => {
  it('shows rates and ratios stored as fractions', () => {
    expect(rate(0.0415)).toBe('4.15%');
    expect(ratio(0.27548)).toBe('27.5%');
  });

  it.each([
    [300, '25 years'],
    [277, '23 years 1 month'],
    [14, '1 year 2 months'],
    [12, '1 year'],
    [1, '1 month'],
    [0, '0 months'],
  ])('writes %i months as "%s"', (months, text) => {
    expect(term(months)).toBe(text);
  });

  it('shows an API date without shifting it to the browser time zone', () => {
    expect(day('2026-12-28')).toBe('28 Dec 2026');
  });

  it('parses amounts the way people type them', () => {
    expect(parseAmount('12 500,50')).toBe(12500.5);
    expect(parseAmount('10000')).toBe(10000);
    expect(parseAmount('')).toBeNaN();
    expect(parseAmount('abc')).toBeNaN();
  });

  it('names the rate types', () => {
    expect(rateLabel('Fixed')).toBe('Fixed');
    expect(rateLabel('Variable')).toBe('Variable (Euribor + margin)');
  });
});
