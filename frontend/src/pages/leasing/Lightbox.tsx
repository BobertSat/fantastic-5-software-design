import { useEffect, useRef, useState, type CSSProperties, type MouseEvent } from 'react';
import { createPortal } from 'react-dom';
import { Icon } from '../../components/Icon';
import { nearestStep, wrap } from '../../components/loop';
import type { CarPhoto } from './carPhotos';

/**
 * A car's photos full size over a dark screen: arrows (and the ← → keys) go round the photos endlessly, the small
 * photos underneath jump to one, and the ✕, Esc or a click on the dark background closes it.
 */
export function Lightbox({ model, photos, start, onClose }: { model: string; photos: CarPhoto[]; start: number; onClose: () => void }) {
  const [step, setStep] = useState(start);
  const closeButton = useRef<HTMLButtonElement>(null);
  const count = photos.length;
  const current = wrap(step, count);
  const shown = count > 1 ? [-1, 0, 1] : [0];

  useEffect(() => {
    closeButton.current?.focus();
    // The page behind doesn't scroll while the photos are open.
    const before = document.body.style.overflow;
    document.body.style.overflow = 'hidden';
    return () => {
      document.body.style.overflow = before;
    };
  }, []);

  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') {
        onClose();
      } else if (e.key === 'ArrowRight') {
        setStep((s) => s + 1);
      } else if (e.key === 'ArrowLeft') {
        setStep((s) => s - 1);
      }
    };
    window.addEventListener('keydown', onKey);
    return () => window.removeEventListener('keydown', onKey);
  }, [onClose]);

  // Clicks on the photo and the controls stay inside; a click on the dark background closes.
  const inside = (e: MouseEvent) => e.stopPropagation();

  return createPortal(
    <div className="lightbox" role="dialog" aria-modal="true" aria-label={`Photos of the ${model}`} onClick={onClose}>
      <button ref={closeButton} type="button" className="lightbox-close" aria-label="Close the photos" onClick={onClose}>
        <Icon name="close" size={28} />
      </button>
      <div className="lightbox-stage" onClick={inside}>
        {shown.map((offset) => {
          const at = step + offset;
          return (
            <div key={at} className="lightbox-slide" style={{ '--k': offset } as CSSProperties}>
              <img src={photos[wrap(at, count)].src} alt={offset === 0 ? `${model}, photo ${current + 1} of ${count}` : ''} aria-hidden={offset !== 0} />
            </div>
          );
        })}
      </div>
      {count > 1 && (
        <>
          <button
            type="button"
            className="carousel-arrow glass lightbox-prev"
            aria-label="Previous photo"
            onClick={(e) => {
              inside(e);
              setStep(step - 1);
            }}
          >
            <Icon name="left" size={26} />
          </button>
          <button
            type="button"
            className="carousel-arrow glass lightbox-next"
            aria-label="Next photo"
            onClick={(e) => {
              inside(e);
              setStep(step + 1);
            }}
          >
            <Icon name="right" size={26} />
          </button>
          <div className="lightbox-thumbs" onClick={inside}>
            {photos.map((p, i) => (
              <button key={p.src} type="button" aria-label={`Photo ${i + 1}`} aria-current={i === current} onClick={() => setStep(nearestStep(step, i, count))}>
                <img src={p.src} alt="" />
              </button>
            ))}
          </div>
        </>
      )}
    </div>,
    document.body,
  );
}
