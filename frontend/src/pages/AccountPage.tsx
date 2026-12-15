import { Link, useParams } from 'react-router-dom';
import { getAccount, getTransactions } from '../api/endpoints';
import type { AccountView, TransactionView } from '../api/types';
import { useLoad } from '../api/useLoad';
import { Section } from '../components/Section';
import { dateTime, iban, money } from '../format';

const typeNames: Record<string, string> = { CardPayment: 'Card payment', RoundUp: 'Round-up' };

// One account and its ledger (the "View in Ledger" target of SCR-22).
export function AccountPage() {
  const { id = '' } = useParams();
  // The router keeps this page when only :id changes (back/forward), so a new key loads the other account.
  return <Account key={id} id={id} />;
}

function Account({ id }: { id: string }) {
  const account = useLoad(() => getAccount(id));
  const transactions = useLoad(() => getTransactions(id));

  return (
    <div className="account">
      <Link className="back-link" to="/accounts">
        Back to my accounts
      </Link>
      <h1>Account</h1>
      <section className="card" aria-labelledby="details-title">
        <h2 id="details-title">Details</h2>
        <Section error={account.error} loaded={account.data}>
          {(a) => <Details account={a} />}
        </Section>
      </section>
      <section className="card" aria-labelledby="transactions-title">
        <h2 id="transactions-title">Transactions</h2>
        <Section error={transactions.error} loaded={transactions.data}>
          {(t) => <Transactions transactions={t} />}
        </Section>
      </section>
    </div>
  );
}

function Details({ account }: { account: AccountView }) {
  return (
    <>
      <p className="mono">
        {iban(account.iban)}
        {account.status !== 'Active' && <span className="badge">{account.status}</span>}
      </p>
      <div className="totals">
        <div className="total">
          <span className="muted">Balance</span>
          <span className="amount">{money(account.balance, account.currency)}</span>
        </div>
        <div className="total">
          <span className="muted">Available</span>
          <span className="amount">{money(account.availableBalance, account.currency)}</span>
        </div>
      </div>
    </>
  );
}

function Transactions({ transactions }: { transactions: TransactionView[] }) {
  if (transactions.length === 0) {
    return <p className="muted">No transactions yet.</p>;
  }
  return (
    <table>
      <thead>
        <tr>
          <th>Date</th>
          <th>Type</th>
          <th>Description</th>
          <th className="num">Amount</th>
        </tr>
      </thead>
      <tbody>
        {transactions.map((t) => (
          <tr key={t.id}>
            <td>{dateTime(t.createdAt)}</td>
            <td>{typeNames[t.type] ?? t.type}</td>
            <td>{t.description}</td>
            <td className="num">{money(t.amount, t.currency)}</td>
          </tr>
        ))}
      </tbody>
    </table>
  );
}
