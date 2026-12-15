import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { Collapse } from './Collapse';

// jsdom has no Web Animations API, so this is the plain show/hide path; the sliding itself was checked in a browser.
describe('Collapse', () => {
  it('shows its content only while open', () => {
    const { rerender } = render(
      <Collapse open={false}>
        <p>Panel</p>
      </Collapse>,
    );
    expect(screen.queryByText('Panel')).toBeNull();

    rerender(
      <Collapse open>
        <p>Panel</p>
      </Collapse>,
    );
    expect(screen.getByText('Panel')).toBeInTheDocument();

    rerender(
      <Collapse open={false}>
        <p>Panel</p>
      </Collapse>,
    );
    expect(screen.queryByText('Panel')).toBeNull();
  });

  it('shows content that is open from the start', () => {
    render(
      <Collapse open>
        <p>Panel</p>
      </Collapse>,
    );
    expect(screen.getByText('Panel')).toBeInTheDocument();
  });
});
