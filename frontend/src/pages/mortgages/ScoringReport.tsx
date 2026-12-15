import { Link } from 'react-router-dom';
import type { MortgageDetails, ScoringResult, ScoringRuleView } from '../../api/mortgages';
import { ratio } from './mortgageFormat';

const ruleLabels: Record<string, string> = {
  CreditBureau: 'Credit score',
  DTI: 'Debt-to-income',
  LTV: 'Loan-to-value',
  StressTest: 'Debt-to-income if rates rise by 2 points',
};

function show(rule: ScoringRuleView, value: number) {
  return rule.name === 'CreditBureau' ? String(value) : ratio(value);
}

/** SCR-07: each automated check with its value and limit (ADR-M005, ADR-M014). */
export function ScoringReport({ scoring }: { scoring: ScoringResult }) {
  return (
    <table aria-label="Credit checks">
      <thead>
        <tr>
          <th>Check</th>
          <th className="num">Yours</th>
          <th className="num">Limit</th>
          <th>Result</th>
        </tr>
      </thead>
      <tbody>
        {scoring.rules.map((rule) => (
          <tr key={rule.name}>
            <td>{ruleLabels[rule.name] ?? rule.name}</td>
            <td className="num">{show(rule, rule.value)}</td>
            <td className="num">
              {rule.name === 'CreditBureau' ? 'at least ' : 'at most '}
              {show(rule, rule.limit)}
            </td>
            <td>
              {rule.informational ? (
                <span className="muted">for information</span>
              ) : rule.passed ? (
                <span className="gain">Passed</span>
              ) : (
                <span className="loss">Not passed</span>
              )}
            </td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}

/**
 * SCR-07B, which the spec doesn't have (ADR-M024): why the application was declined and what would change the
 * outcome, instead of a bare "Rejected".
 */
export function Rejection({ mortgage }: { mortgage: MortgageDetails }) {
  const failed = new Set(mortgage.scoring?.rules.filter((r) => !r.passed && !r.informational).map((r) => r.name));
  return (
    <section className="card" aria-labelledby="rejection-title">
      <h2 id="rejection-title">We can't offer this mortgage</h2>
      <ul>
        {mortgage.rejectionReasons.map((reason) => (
          <li key={reason}>{reason}</li>
        ))}
      </ul>
      {mortgage.scoring && <ScoringReport scoring={mortgage.scoring} />}
      <h3>What you can do</h3>
      <ul>
        {failed.has('DTI') && <li>Borrow less, choose a longer term, or pay off other loans first, so the payments take a smaller part of your income.</li>}
        {failed.has('LTV') && <li>Make a larger down payment: at least 15% of the property price.</li>}
        {failed.has('CreditBureau') && <li>Check your credit report with the bureau; we can't approve a score below the minimum.</li>}
        <li>Nothing was signed and no money moved.</li>
      </ul>
      <Link className="action-link" to="/mortgages/apply">Apply again with different details</Link>
    </section>
  );
}
