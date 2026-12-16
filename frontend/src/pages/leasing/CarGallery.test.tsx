import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { CarGallery } from './CarGallery';
import { carPhotos } from './carPhotos';

describe('car gallery', () => {
  it('slides through the photos with the arrows, round from the first to the last and back', async () => {
    render(<CarGallery model="Audi Q4 45 e-tron" />);
    expect(screen.getByRole('img', { name: 'Audi Q4 45 e-tron, photo 1 of 3' })).toBeInTheDocument();

    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Previous photo' }));
    expect(screen.getByRole('img', { name: 'Audi Q4 45 e-tron, photo 3 of 3' })).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Next photo' }));
    expect(screen.getByRole('img', { name: 'Audi Q4 45 e-tron, photo 1 of 3' })).toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Photo 2' }));
    expect(screen.getByRole('img', { name: 'Audi Q4 45 e-tron, photo 2 of 3' })).toBeInTheDocument();
  });

  it('opens the photo on show full size, goes round there too, and closes with the cross or Esc', async () => {
    render(<CarGallery model="Audi Q4 45 e-tron" />);
    const user = userEvent.setup();
    await user.click(screen.getByRole('button', { name: 'Next photo' }));
    await user.click(screen.getByRole('button', { name: 'Show the photo full size' }));

    const big = screen.getByRole('dialog', { name: 'Photos of the Audi Q4 45 e-tron' });
    expect(within(big).getByRole('img', { name: 'Audi Q4 45 e-tron, photo 2 of 3' })).toBeInTheDocument();
    expect(within(big).getByRole('button', { name: 'Close the photos' })).toHaveFocus();

    await user.keyboard('{ArrowRight}{ArrowRight}');
    expect(within(big).getByRole('img', { name: 'Audi Q4 45 e-tron, photo 1 of 3' })).toBeInTheDocument();
    await user.click(within(big).getByRole('button', { name: 'Photo 3' }));
    expect(within(big).getByRole('img', { name: 'Audi Q4 45 e-tron, photo 3 of 3' })).toBeInTheDocument();

    await user.keyboard('{Escape}');
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();

    await user.click(screen.getByRole('button', { name: 'Show the photo full size' }));
    await user.click(screen.getByRole('button', { name: 'Close the photos' }));
    expect(screen.queryByRole('dialog')).not.toBeInTheDocument();
  });

  it('shows one photo per car in stock, and one for a car that is out of stock', () => {
    expect(carPhotos('Porsche Taycan 4S', 2)).toHaveLength(2);
    expect(carPhotos('Tesla Model 3 Long Range', 5)).toHaveLength(5);
    expect(carPhotos('Tesla Model 3 Long Range', 1)).toHaveLength(1);
    expect(carPhotos('Volkswagen ID.4', 0)).toHaveLength(1);

    render(<CarGallery model="Porsche Taycan 4S" stock={2} />);
    expect(screen.getAllByRole('button', { name: /^Photo \d$/ })).toHaveLength(2);
  });

  it('shows nothing for a car without photos', () => {
    const { container } = render(<CarGallery model="Lada Niva" />);
    expect(container).toBeEmptyDOMElement();
  });
});
