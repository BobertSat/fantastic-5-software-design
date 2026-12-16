import { useLayoutEffect, useRef, useState, type ReactNode } from 'react';

const duration = 300;
const easing = 'cubic-bezier(0.2, 0.7, 0.3, 1)';

/**
 * Slides its content open when `open` turns true and shut when it turns false, so what is below moves smoothly both
 * ways. The content stays on the page until it has slid shut. A click halfway turns the slide around from where it is
 * instead of jumping. Without the Web Animations API (or with reduced motion) it simply shows and hides.
 */
export function Collapse({ open, children }: { open: boolean; children: ReactNode }) {
  // Whether the content is on the page: from opening until it has finished sliding shut.
  const [shown, setShown] = useState(open);
  if (open && !shown) {
    setShown(true);
  }
  const ref = useRef<HTMLDivElement>(null);
  const running = useRef<Animation | null>(null);
  const firstRender = useRef(true);

  useLayoutEffect(() => {
    const el = ref.current;
    const initial = firstRender.current;
    firstRender.current = false;
    if (!el || initial) {
      return;
    }
    const reduced = window.matchMedia?.('(prefers-reduced-motion: reduce)').matches;
    if (typeof el.animate !== 'function' || reduced) {
      if (!open) {
        setShown(false);
      }
      return;
    }

    // Where it is now: halfway through a slide, fully open, or (just added) not open at all.
    const midway = running.current !== null;
    const height = el.getBoundingClientRect().height;
    const opacity = Number(getComputedStyle(el).opacity);
    running.current?.cancel();
    const full = el.scrollHeight;
    const from = midway ? { height, opacity } : open ? { height: 0, opacity: 0 } : { height: full, opacity: 1 };
    const to = open ? { height: full, opacity: 1 } : { height: 0, opacity: 0 };

    const animation = el.animate(
      [
        { height: `${from.height}px`, opacity: from.opacity, overflow: 'hidden' },
        { height: `${to.height}px`, opacity: to.opacity, overflow: 'hidden' },
      ],
      {
        // A turned-around slide only travels the part that is left, at the same speed.
        duration: full > 0 ? Math.max(120, (duration * Math.abs(to.height - from.height)) / full) : duration,
        easing,
        // Shut stays shut until it is taken off the page; open goes back to its natural height, so it can still grow.
        fill: open ? 'none' : 'forwards',
      },
    );
    running.current = animation;
    animation.onfinish = () => {
      running.current = null;
      if (!open) {
        setShown(false);
      }
    };
  }, [open]);

  useLayoutEffect(() => () => running.current?.cancel(), []);

  return shown ? (
    <div ref={ref} className="collapse">
      {children}
    </div>
  ) : null;
}
