import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { AppRoutes } from '@/App';

function renderAt(initialRoute = '/') {
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });

  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter initialEntries={[initialRoute]}>
        <AppRoutes />
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

describe('ORBIT Application Shell & Navigation', () => {
  beforeEach(() => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        const url = String(input);
        if (url.includes('health')) {
          return new Response(
            JSON.stringify({
              status: 'ok',
              service: url.includes('supplier') ? 'SupplierService' : 'AuditService',
              environment: 'Local',
              version: '1.0.0',
            }),
            { status: 200, headers: { 'Content-Type': 'application/json' } },
          );
        }

        return new Response(JSON.stringify({ items: [], next_cursor: null, limit: 25 }), {
          status: 200,
          headers: { 'Content-Type': 'application/json' },
        });
      }),
    );
  });

  it('renders the application shell and Dashboard', () => {
    renderAt('/');

    expect(screen.getByText('ORBIT')).toBeInTheDocument();
    expect(screen.getByText('ORBIT Local Foundation')).toBeInTheDocument();

    const nav = screen.getByRole('navigation', { name: 'Primary Navigation' });
    expect(within(nav).getByRole('link', { name: /Suppliers/i })).toBeInTheDocument();
  });

  it('navigates between Dashboard, Suppliers, and deferred Stage placeholders', async () => {
    const user = userEvent.setup();
    renderAt('/');

    const nav = screen.getByRole('navigation', { name: 'Primary Navigation' });

    await user.click(within(nav).getByRole('link', { name: /Documents/i }));
    expect(screen.getByText('Module Deferred Until Stage 2')).toBeInTheDocument();

    await user.click(within(nav).getByRole('link', { name: /Investigations/i }));
    expect(screen.getByText('Module Deferred Until Stage 4–5')).toBeInTheDocument();

    await user.click(within(nav).getByRole('link', { name: /Suppliers/i }));
    expect(screen.getByText('Register Supplier')).toBeInTheDocument();
  });
});
