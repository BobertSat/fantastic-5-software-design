import { describe, expect, it } from 'vitest';
import { nearestStep, wrap } from './loop';

describe('endless carousel steps', () => {
  it('lands past the last item on the first again, both ways', () => {
    expect([0, 1, 2, 3, 4, 5, 6].map((s) => wrap(s, 3))).toEqual([0, 1, 2, 0, 1, 2, 0]);
    expect([-1, -2, -3, -4].map((s) => wrap(s, 3))).toEqual([2, 1, 0, 2]);
  });

  it('jumps to an item the short way round', () => {
    expect(nearestStep(3, 2, 3)).toBe(2); // item 0 -> item 2: one step back, not two forward
    expect(nearestStep(3, 1, 3)).toBe(4); // item 0 -> item 1: one step forward
    expect(nearestStep(-1, 2, 3)).toBe(-1); // already there
    expect(nearestStep(10, 0, 4)).toBe(12); // item 2 -> item 0 with four items: two steps either way
  });
});
