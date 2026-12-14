import { Link } from 'react-router-dom';
import { getVehicles, type Vehicle } from '../../api/leasing';
import { useLoad } from '../../api/useLoad';
import { Section } from '../../components/Section';
import { money } from '../../format';

// SCR-11: the vehicle catalog. "Configure lease" starts the builder (SCR-12) with the chosen car.
export function CatalogPage() {
  const vehicles = useLoad(getVehicles);

  return (
    <div className="leasing">
      <h1>Vehicle catalog</h1>
      <p>
        <Link to="/leasing">Back to my leases</Link>
      </p>
      <Section error={vehicles.error} loaded={vehicles.data}>
        {(list) => (list.length === 0 ? <p className="muted">No cars are offered right now.</p> : list.map((v) => <Car key={v.id} vehicle={v} />))}
      </Section>
    </div>
  );
}

function Car({ vehicle }: { vehicle: Vehicle }) {
  const inStock = vehicle.stock > 0;
  return (
    <section className="card vehicle" aria-labelledby={`car-${vehicle.id}`}>
      <h2 id={`car-${vehicle.id}`}>{vehicle.model}</h2>
      <p>
        Price: <strong>{money(vehicle.price, 'EUR')}</strong> <span className="muted">| Dealer: {vehicle.dealerName}</span>
      </p>
      <p className={inStock ? 'muted' : 'warning'}>{inStock ? `In stock: ${vehicle.stock}` : 'Not in stock'}</p>
      {inStock ? (
        <Link className="button" to={`/leasing/new?vehicle=${vehicle.id}`} aria-label={`Configure a lease for the ${vehicle.model}`}>
          Configure lease
        </Link>
      ) : (
        <button type="button" disabled>
          Configure lease
        </button>
      )}
    </section>
  );
}
