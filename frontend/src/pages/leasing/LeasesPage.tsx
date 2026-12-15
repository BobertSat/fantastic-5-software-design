import { Link } from 'react-router-dom';
import { getLeases, getVehicles, type LeasingContract, type Vehicle } from '../../api/leasing';
import { useLoad } from '../../api/useLoad';
import { EmptyState } from '../../components/EmptyState';
import { Section } from '../../components/Section';
import { money } from '../../format';
import { day, StateBadge } from './leasingFormat';

// The customer's leases and quotes, newest first, and the way into the catalog (SCR-11).
export function LeasesPage() {
  const leases = useLoad(getLeases);
  const vehicles = useLoad(getVehicles);

  return (
    <div className="leasing">
      <h1>Leasing</h1>
      <p className="page-intro">Lease a new car for a fixed monthly fee, with insurance arranged for you.</p>
      <Link className="button" to="/leasing/catalog">
        Browse the catalog
      </Link>
      <section className="card" aria-labelledby="my-leases-title">
        <h2 id="my-leases-title">My leases</h2>
        <Section error={leases.error} loaded={leases.data}>
          {(list) => <LeaseList leases={list} vehicles={vehicles.data ?? []} />}
        </Section>
      </section>
    </div>
  );
}

function LeaseList({ leases, vehicles }: { leases: LeasingContract[]; vehicles: Vehicle[] }) {
  if (leases.length === 0) {
    return (
      <EmptyState icon="car" title="You have no leases yet.">
        Choose a car in the catalog to get a quote with the monthly fee.
      </EmptyState>
    );
  }
  return (
    <table>
      <thead>
        <tr>
          <th>Car</th>
          <th>State</th>
          <th className="num">Monthly</th>
          <th>Next payment</th>
          <th />
        </tr>
      </thead>
      <tbody>
        {leases.map((l) => {
          const model = vehicles.find((v) => v.id === l.vehicleId)?.model ?? 'Car';
          const quoted = day(l.createdAt.slice(0, 10));
          return (
            <tr key={l.id}>
              <td>
                {model} <span className="muted">{l.termMonths} months</span>
              </td>
              <td>
                <StateBadge state={l.status} />
              </td>
              <td className="num">{money(l.monthlyFee, 'EUR')}</td>
              <td>{l.nextBillingDate ? day(l.nextBillingDate) : '—'}</td>
              <td>
                <Link to={`/leasing/${l.id}`} aria-label={`${l.status === 'Draft' ? 'Continue' : 'Open'} the ${model} lease quoted on ${quoted}`}>
                  {l.status === 'Draft' ? 'Continue' : 'Open'}
                </Link>
              </td>
            </tr>
          );
        })}
      </tbody>
    </table>
  );
}
