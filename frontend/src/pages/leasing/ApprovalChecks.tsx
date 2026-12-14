import type { ApprovalCheck } from '../../api/leasing';

const checks: { check: ApprovalCheck; name: string; what: string }[] = [
  { check: 'Balance', name: 'Balance', what: 'Money for the down payment and the first monthly fee' },
  { check: 'Insurance', name: 'Insurance', what: 'The insurer covers the car' },
  { check: 'Dealer', name: 'Dealer', what: 'The dealer has the car available' },
];

type Outcome = { kind: 'pending' } | { kind: 'passed' } | { kind: 'failed'; check: ApprovalCheck };

// SCR-13's facade pipeline. The API returns the outcome and, for a rejection, the check that refused it (ADR-L004).
// The facade stops at the first failing check, so the ones after it were never run (ADR-L003).
export function ApprovalChecks({ outcome }: { outcome: Outcome }) {
  const failedAt = outcome.kind === 'failed' ? checks.findIndex((c) => c.check === outcome.check) : -1;
  return (
    <table aria-label="Approval checks">
      <tbody>
        {checks.map((c, i) => {
          const status =
            outcome.kind === 'pending'
              ? { text: 'Checked when you accept', className: 'muted' }
              : outcome.kind === 'passed' || i < failedAt
                ? { text: 'OK', className: 'gain' }
                : i === failedAt
                  ? { text: 'Refused', className: 'loss' }
                  : { text: 'Not checked', className: 'muted' };
          return (
            <tr key={c.check}>
              <th scope="row">
                {i + 1}. {c.name}
              </th>
              <td>{c.what}</td>
              <td className={status.className}>{status.text}</td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}
