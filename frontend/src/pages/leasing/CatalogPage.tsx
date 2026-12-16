import { useState } from 'react';
import { Link } from 'react-router-dom';
import { getVehicles, type Vehicle } from '../../api/leasing';
import { useLoad } from '../../api/useLoad';
import { Section } from '../../components/Section';
import { money } from '../../format';
import { carPhotos } from './carPhotos';
import { Lightbox } from './Lightbox';

// SCR-11: the vehicle catalog. "Configure lease" starts the builder (SCR-12) with the chosen car.
export function CatalogPage() {
  const vehicles = useLoad(getVehicles);

  return (
    <div className="leasing">
      <Link className="back-link" to="/leasing">
        Back to my leases
      </Link>
      <h1>Vehicle catalog</h1>
      <p className="page-intro">Choose a car from our partner dealers, then set up your lease.</p>
      <Section error={vehicles.error} loaded={vehicles.data}>
        {(list) =>
          list.length === 0 ? (
            <p className="muted">No cars are offered right now.</p>
          ) : (
            <div className="vehicle-grid">
              {list.map((v) => (
                <Car key={v.id} vehicle={v} />
              ))}
            </div>
          )
        }
      </Section>
    </div>
  );
}

function Car({ vehicle }: { vehicle: Vehicle }) {
  const inStock = vehicle.stock > 0;
  // One photo per car in stock; a car that's out of stock shows one, greyed out and not clickable.
  const photos = carPhotos(vehicle.model, vehicle.stock);
  const photo = photos[0];
  const [big, setBig] = useState(false);
  return (
    <section className="card vehicle" aria-labelledby={`car-${vehicle.id}`}>
      {photo &&
        (inStock ? (
          <button type="button" className="vehicle-photo" aria-label={`Show the photos of the ${vehicle.model}`} onClick={() => setBig(true)}>
            <img src={photo.src} alt={vehicle.model} loading="lazy" />
          </button>
        ) : (
          <div className="vehicle-photo unavailable">
            <img src={photo.src} alt={`${vehicle.model} (not in stock)`} loading="lazy" />
          </div>
        ))}
      {big && <Lightbox model={vehicle.model} photos={photos} start={0} onClose={() => setBig(false)} />}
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
