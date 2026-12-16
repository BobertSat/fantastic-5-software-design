import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { watchReveals } from './reveal';

describe('watchReveals', () => {
  let root: HTMLDivElement;
  let stop: () => void;
  let reduced: boolean;
  const animate = vi.fn();

  beforeEach(() => {
    reduced = false;
    animate.mockClear();
    // jsdom has neither the Web Animations API nor matchMedia.
    HTMLElement.prototype.animate = animate;
    window.matchMedia = vi.fn().mockImplementation(() => ({ get matches() { return reduced; } }));
    root = document.createElement('div');
    document.body.appendChild(root);
    stop = watchReveals(root);
  });

  afterEach(() => {
    stop();
    root.remove();
  });

  const settle = () => new Promise((resolve) => setTimeout(resolve, 0));

  it('slides open a message or card form when it is added', async () => {
    const message = document.createElement('p');
    message.setAttribute('role', 'alert');
    const form = document.createElement('form');
    form.className = 'card-form';
    root.append(message, form);
    await settle();

    expect(animate).toHaveBeenCalledTimes(2);
    const [frames] = animate.mock.calls[0];
    expect(frames[0]).toMatchObject({ height: '0px', opacity: '0' });
  });

  it('leaves other elements, and things inside a newly added page, alone', async () => {
    const page = document.createElement('section');
    page.innerHTML = '<p role="status">Loaded</p>';
    root.append(page);
    await settle();

    expect(animate).not.toHaveBeenCalled();
  });

  it('does nothing when the user asked for reduced motion', async () => {
    reduced = true;
    const warning = document.createElement('div');
    warning.className = 'warning';
    root.append(warning);
    await settle();

    expect(animate).not.toHaveBeenCalled();
  });
});
