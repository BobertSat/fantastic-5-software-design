import { render, screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { Section } from './Section';

describe('Section', () => {
  it('keeps the last data but says when a reload failed', () => {
    render(
      <Section error="Server error" loaded={['o1']}>
        {(orders) => <p>{orders.length} orders</p>}
      </Section>,
    );
    expect(screen.getByText('1 orders')).toBeInTheDocument();
    expect(screen.getByRole('alert')).toHaveTextContent("Couldn't refresh: Server error");
  });
});
