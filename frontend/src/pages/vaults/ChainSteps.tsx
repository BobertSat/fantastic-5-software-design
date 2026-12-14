import type { ChainStep } from '../../api/vaults';

const steps: { step: ChainStep; what: string }[] = [
  { step: 'Balance', what: 'The money is still in the vault' },
  { step: 'Signatures', what: 'Enough members approved' },
  { step: 'Payment', what: 'Paid to the IBAN' },
];

// SCR-20's Chain of Responsibility (ADR-V004). The API returns the outcome and, when the chain stopped it, the
// handler that did (ADR-V005); the chain stops at the first that fails, so the ones after it never ran.
export function ChainSteps({ failedStep }: { failedStep: ChainStep | null }) {
  const failedAt = failedStep ? steps.findIndex((s) => s.step === failedStep) : -1;
  return (
    <table aria-label="Payout steps">
      <tbody>
        {steps.map((s, i) => {
          const status =
            failedAt < 0 || i < failedAt
              ? { text: 'OK', className: 'gain' }
              : i === failedAt
                ? { text: 'Failed', className: 'loss' }
                : { text: 'Not run', className: 'muted' };
          return (
            <tr key={s.step}>
              <th scope="row">
                {i + 1}. {s.step}
              </th>
              <td>{s.what}</td>
              <td className={status.className}>{status.text}</td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}
