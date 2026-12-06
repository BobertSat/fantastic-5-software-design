import type { HistoryPoint } from '../api/types';

const Width = 600;
const Height = 160;
const Pad = 8;

// Portfolio value vs. money put in over time (ADR-I009). A plain SVG: two lines, no chart library needed.
export function HistoryChart({ points }: { points: HistoryPoint[] }) {
  if (points.length < 2) {
    return <p className="muted">The chart appears after two daily snapshots.</p>;
  }

  const values = points.flatMap((p) => [p.valueEur, p.investedEur]);
  const min = Math.min(...values);
  const max = Math.max(...values);
  const span = max - min || 1;
  const x = (i: number) => Pad + (i * (Width - 2 * Pad)) / (points.length - 1);
  const y = (v: number) => Height - Pad - ((v - min) * (Height - 2 * Pad)) / span;
  const line = (pick: (p: HistoryPoint) => number) => points.map((p, i) => `${x(i).toFixed(1)},${y(pick(p)).toFixed(1)}`).join(' ');

  const first = points[0];
  const last = points[points.length - 1];
  return (
    <figure className="chart">
      <svg
        viewBox={`0 0 ${Width} ${Height}`}
        role="img"
        aria-label={`Portfolio value from ${first.date} to ${last.date}: ${first.valueEur.toFixed(2)} to ${last.valueEur.toFixed(2)} EUR`}
      >
        <polyline className="invested" fill="none" points={line((p) => p.investedEur)} />
        <polyline className="value" fill="none" points={line((p) => p.valueEur)} />
      </svg>
      <figcaption>
        <span className="key value">Value</span> <span className="key invested">Money put in</span>
      </figcaption>
    </figure>
  );
}
