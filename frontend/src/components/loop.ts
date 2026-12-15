// Endless carousels (cards, car photos): the position counts steps, not items, so it keeps growing past the last item
// and every slide goes the way it was asked for: 1 2 3 1 2 3 … to the right, and the same to the left.

/** The item a step lands on: wrap(4, 3) = 1, wrap(-1, 3) = 2. */
export function wrap(step: number, count: number) {
  return ((step % count) + count) % count;
}

/** The step nearest to `from` that shows item `target`, so jumping there (a dot) takes the short way round. */
export function nearestStep(from: number, target: number, count: number) {
  const ahead = wrap(target - from, count);
  return from + (ahead > count / 2 ? ahead - count : ahead);
}
