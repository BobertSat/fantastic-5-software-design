// What appears after a click (a message, the form under a card, a confirmation) slides open instead of popping in: it
// grows from no height while fading in, so the content below moves down smoothly instead of jumping. Done with the Web
// Animations API from the element's measured size, so it works in every browser (CSS can't animate to `height: auto`
// everywhere yet).

/** The kinds of element that appear on a click, here and on every page; `.reveal` marks any other. */
const revealed = '[role="alert"], [role="status"], .card-form, .warning, .success-box, .qr, .reveal';

function slideOpen(el: HTMLElement) {
  const style = getComputedStyle(el);
  if (typeof el.animate !== 'function' || style.display === 'inline' || style.display === 'none') {
    return;
  }
  const open = {
    height: `${el.offsetHeight}px`,
    paddingTop: style.paddingTop,
    paddingBottom: style.paddingBottom,
    marginTop: style.marginTop,
    marginBottom: style.marginBottom,
    opacity: '1',
    overflow: 'hidden',
  };
  const closed = { height: '0px', paddingTop: '0px', paddingBottom: '0px', marginTop: '0px', marginBottom: '0px', opacity: '0', overflow: 'hidden' };
  el.animate([closed, open], { duration: 350, easing: 'cubic-bezier(0.2, 0.7, 0.3, 1)' });
}

/** Watches the page and slides open each such element as it is added. Returns a function that stops watching. */
export function watchReveals(root: HTMLElement): () => void {
  const reducedMotion = window.matchMedia('(prefers-reduced-motion: reduce)');
  const observer = new MutationObserver((records) => {
    if (reducedMotion.matches) {
      return;
    }
    for (const record of records) {
      for (const node of record.addedNodes) {
        // Only the element that was added itself, not everything inside a whole new page.
        if (node instanceof HTMLElement && node.matches(revealed)) {
          slideOpen(node);
        }
      }
    }
  });
  observer.observe(root, { childList: true, subtree: true });
  return () => observer.disconnect();
}
