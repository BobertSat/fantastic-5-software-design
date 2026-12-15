import { useState, type CSSProperties } from 'react';
import { Icon } from '../../components/Icon';
import { nearestStep, wrap } from '../../components/loop';
import { carPhotos } from './carPhotos';
import { Lightbox } from './Lightbox';

/**
 * A car's photos, one at a time, in an endless loop: the arrows keep sliding the same way (after the last photo the
 * first comes in from the right) and the dots jump to a photo. A click on the photo opens it full size. With
 * `stock`, one photo per car in stock.
 */
export function CarGallery({ model, stock }: { model: string; stock?: number }) {
  const photos = carPhotos(model, stock);
  const [step, setStep] = useState(0);
  const [big, setBig] = useState(false);
  if (photos.length === 0) {
    return null;
  }
  const count = photos.length;
  const current = wrap(step, count);
  // The photo on show and its neighbours on both sides, ready to slide in; each keeps its key while it slides.
  const shown = count > 1 ? [-1, 0, 1] : [0];

  return (
    <figure className="car-gallery" aria-label={`Photos of the ${model}`}>
      <div className="car-gallery-frame">
        {shown.map((offset) => {
          const at = step + offset;
          return (
            <div key={at} className="car-gallery-slide" style={{ '--k': offset } as CSSProperties}>
              <img src={photos[wrap(at, count)].src} alt={offset === 0 ? `${model}, photo ${current + 1} of ${count}` : ''} aria-hidden={offset !== 0} />
            </div>
          );
        })}
        <button type="button" className="photo-open" aria-label="Show the photo full size" onClick={() => setBig(true)} />
        {count > 1 && (
          <>
            <button type="button" className="carousel-arrow glass prev" aria-label="Previous photo" onClick={() => setStep(step - 1)}>
              <Icon name="left" />
            </button>
            <button type="button" className="carousel-arrow glass next" aria-label="Next photo" onClick={() => setStep(step + 1)}>
              <Icon name="right" />
            </button>
          </>
        )}
      </div>
      {count > 1 && (
        <div className="carousel-dots">
          {photos.map((p, i) => (
            <button key={p.src} type="button" aria-label={`Photo ${i + 1}`} aria-current={i === current} onClick={() => setStep(nearestStep(step, i, count))} />
          ))}
        </div>
      )}
      {big && <Lightbox model={model} photos={photos} start={current} onClose={() => setBig(false)} />}
    </figure>
  );
}
