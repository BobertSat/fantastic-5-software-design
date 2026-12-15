import { screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { fakeApi } from '../../test/fakeApi';
import { dashboard, loginResult, profile } from '../../test/fixtures';
import { active, approved, listItem, rejected } from '../../test/mortgageFixtures';
import { renderApp, signedInAs } from '../../test/render';

afterEach(() => vi.unstubAllGlobals());

describe('my mortgages', () => {
  it('lists each mortgage with its state and amounts and links to it', async () => {
    fakeApi({
      'GET /api/users/me': { status: 200, body: profile },
      'GET /api/mortgages': { status: 200, body: [listItem(active), listItem({ ...rejected, id: 'm-2' })] },
    });
    signedInAs(loginResult);
    renderApp('/mortgages');

    const table = await screen.findByRole('table');
    const rows = within(table).getAllByRole('row');
    expect(rows).toHaveLength(3);
    expect(within(rows[1]).getByText('Active')).toBeInTheDocument();
    expect(within(rows[1]).getByText('€1,072.31')).toBeInTheDocument();
    expect(within(rows[1]).getByText('28 Dec 2026')).toBeInTheDocument();
    expect(within(rows[2]).getByText('Rejected')).toBeInTheDocument();
    expect(within(rows[2]).getAllByText('—')).toHaveLength(2);
    expect(within(rows[1]).getByRole('link', { name: /Open the mortgage/ })).toHaveAttribute('href', '/mortgages/m-1');
    expect(screen.getByRole('link', { name: 'Apply for a mortgage' })).toHaveAttribute('href', '/mortgages/apply');
  });

  it('says so when there are none, and is reachable from the navigation', async () => {
    fakeApi({
      'GET /api/users/me': { status: 200, body: profile },
      'GET /api/dashboard': { status: 200, body: dashboard },
      'GET /api/mortgages': { status: 200, body: [] },
    });
    signedInAs(loginResult);
    renderApp('/');

    const user = userEvent.setup();
    // The menu group slides open first.
    await user.click(screen.getByRole('button', { name: 'Borrowing' }));
    await user.click(screen.getByRole('link', { name: 'Mortgages' }));

    expect(await screen.findByText('You have no mortgage applications yet.')).toBeInTheDocument();
  });

  it('shows the error when the list cannot be loaded', async () => {
    fakeApi({ 'GET /api/users/me': { status: 200, body: profile }, 'GET /api/mortgages': { status: 500, body: { title: 'Server error' } } });
    signedInAs(loginResult);
    renderApp('/mortgages');

    expect(await screen.findByRole('alert')).toHaveTextContent('Server error');
  });

  it('keeps an approved one in the list', async () => {
    fakeApi({ 'GET /api/users/me': { status: 200, body: profile }, 'GET /api/mortgages': { status: 200, body: [listItem(approved)] } });
    signedInAs(loginResult);
    renderApp('/mortgages');

    expect(await screen.findByText('Approved')).toBeInTheDocument();
  });
});
