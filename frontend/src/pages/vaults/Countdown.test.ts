import { describe, expect, it } from 'vitest';
import { timeLeft } from './Countdown';

describe('countdown', () => {
  it('shows hours and minutes, then minutes, then less than a minute, then Expired', () => {
    expect(timeLeft(24 * 3_600_000)).toBe('24 h 0 min left');
    expect(timeLeft(5 * 3_600_000 + 12 * 60_000 + 59_000)).toBe('5 h 12 min left');
    expect(timeLeft(12 * 60_000)).toBe('12 min left');
    expect(timeLeft(59_000)).toBe('less than a minute left');
    expect(timeLeft(0)).toBe('Expired');
    expect(timeLeft(-1)).toBe('Expired');
  });
});
