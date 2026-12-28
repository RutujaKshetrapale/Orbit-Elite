import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter } from 'react-router-dom';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { SuppliersPage } from '@/pages/SuppliersPage';

function renderSuppliersPage() {
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  });

  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter>
        <SuppliersPage />
      </MemoryRouter>
    </QueryClientProvider>,
  );
}

describe('SuppliersPage Vertical Slice', () => {
  beforeEach(() => {
    vi.restoreAllMocks();
  });

  it('creates a supplier, reloads list, and displays supplier detail + audit trail', async () => {
    const user = userEvent.setup();
    const createdSupplier = {
      supplier_id: 'sup_test_001',
      legal_name: 'Helios Industrial GmbH',
      country_code: 'DE',
      tax_id: 'DE123456789',
      registration_number: 'HRB-4455',
      risk_tier: 'LOW',
      onboarding_status: 'PROSPECT',
      created_at: '2026-12-28T10:00:00Z',
    };

    let suppliersStore = [] as Array<typeof createdSupplier>;

    const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input);

      if (url.includes('/api/v1/suppliers?') && (!init?.method || init.method === 'GET')) {
        return new Response(
          JSON.stringify({ items: suppliersStore, next_cursor: null, limit: 25 }),
          { status: 200, headers: { 'Content-Type': 'application/json' } },
        );
      }

      if (url.endsWith('/api/v1/suppliers') && init?.method === 'POST') {
        suppliersStore = [createdSupplier];
        return new Response(JSON.stringify(createdSupplier), {
          status: 201,
          headers: {
            'Content-Type': 'application/json',
            'X-Correlation-ID': 'corr-ui-001',
            'X-Audit-Status': 'RECORDED',
          },
        });
      }

      if (url.endsWith('/api/v1/suppliers/sup_test_001')) {
        return new Response(JSON.stringify(createdSupplier), {
          status: 200,
          headers: { 'Content-Type': 'application/json' },
        });
      }

      if (url.includes('/api/v1/audit-events')) {
        return new Response(
          JSON.stringify({
            items: [
              {
                event_id: 'evt_ui_001',
                correlation_id: 'corr-ui-001',
                actor_type: 'USER',
                actor_id: 'local-analyst',
                actor_role: 'PROCUREMENT_ANALYST',
                source_service: 'SupplierService',
                action: 'SUPPLIER_CREATED',
                resource_type: 'SUPPLIER',
                resource_id: 'sup_test_001',
                previous_state: null,
                new_state: 'PROSPECT',
                payload_hash: 'abcd'.repeat(16),
                timestamp: '2026-12-28T10:00:01Z',
              },
            ],
            next_cursor: null,
            limit: 25,
          }),
          { status: 200, headers: { 'Content-Type': 'application/json' } },
        );
      }

      return new Response('{}', { status: 404 });
    });

    vi.stubGlobal('fetch', fetchMock);

    renderSuppliersPage();

    await user.type(screen.getByLabelText(/Legal Name/i), 'Helios Industrial GmbH');
    const countryInput = screen.getByLabelText(/Country Code/i);
    await user.clear(countryInput);
    await user.type(countryInput, 'DE');
    await user.click(screen.getByRole('button', { name: /Create Supplier/i }));

    await waitFor(() => {
      expect(screen.getByText(/Created Helios Industrial GmbH/i)).toBeInTheDocument();
    });

    expect(screen.getByText('SUPPLIER_CREATED')).toBeInTheDocument();
    expect(screen.getByText(/Audit Status:/i)).toBeInTheDocument();
    expect(screen.getByText('RECORDED')).toBeInTheDocument();
  });
});
