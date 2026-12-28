import { useState } from 'react';
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { Alert } from '@/components/ui/alert';
import { CreateSupplierForm } from '@/components/suppliers/CreateSupplierForm';
import { SupplierDetailCard } from '@/components/suppliers/SupplierDetailCard';
import { SupplierList } from '@/components/suppliers/SupplierList';
import {
  createSupplier,
  getSupplierById,
  listAuditEvents,
  listSuppliers,
} from '@/lib/api';
import type { CreateSupplierRequest, CreateSupplierResult } from '@/types/orbit';

export function SuppliersPage() {
  const queryClient = useQueryClient();
  const [selectedSupplierId, setSelectedSupplierId] = useState<string | null>(null);
  const [lastResult, setLastResult] = useState<CreateSupplierResult | null>(null);

  const suppliersQuery = useQuery({
    queryKey: ['suppliers'],
    queryFn: () => listSuppliers(25),
  });

  const detailQuery = useQuery({
    queryKey: ['supplier', selectedSupplierId],
    queryFn: () => getSupplierById(selectedSupplierId!),
    enabled: Boolean(selectedSupplierId),
  });

  const auditQuery = useQuery({
    queryKey: ['audit-events', 'SUPPLIER', selectedSupplierId],
    queryFn: () =>
      listAuditEvents({
        resourceType: 'SUPPLIER',
        resourceId: selectedSupplierId!,
        limit: 25,
      }),
    enabled: Boolean(selectedSupplierId),
  });

  const createMutation = useMutation({
    mutationFn: (payload: CreateSupplierRequest) => createSupplier(payload),
    onSuccess: async (result) => {
      setLastResult(result);
      setSelectedSupplierId(result.supplier.supplier_id);
      await queryClient.invalidateQueries({ queryKey: ['suppliers'] });
      await queryClient.invalidateQueries({
        queryKey: ['audit-events', 'SUPPLIER', result.supplier.supplier_id],
      });
    },
  });

  async function handleCreate(payload: CreateSupplierRequest) {
    await createMutation.mutateAsync(payload);
  }

  return (
    <div className="space-y-6">
      <div>
        <h2 className="text-2xl font-semibold tracking-tight text-slate-900">Suppliers</h2>
        <p className="mt-1 text-sm text-slate-600">
          Create suppliers in DynamoDB Local and inspect correlated audit events recorded via gRPC.
        </p>
      </div>

      {suppliersQuery.isError ? (
        <Alert variant="destructive">
          Unable to load suppliers from SupplierService:{' '}
          {suppliersQuery.error instanceof Error ? suppliersQuery.error.message : 'Unknown error'}
        </Alert>
      ) : null}

      <div className="grid grid-cols-1 gap-6 lg:grid-cols-12">
        <div className="lg:col-span-5">
          <CreateSupplierForm
            isSubmitting={createMutation.isPending}
            error={createMutation.error}
            lastResult={lastResult}
            onSubmit={handleCreate}
          />
        </div>

        <div className="lg:col-span-7">
          <SupplierDetailCard
            supplier={detailQuery.data ?? null}
            auditEvents={auditQuery.data?.items ?? []}
            isLoadingSupplier={detailQuery.isLoading}
            isLoadingAudit={auditQuery.isLoading}
          />
        </div>
      </div>

      <SupplierList
        suppliers={suppliersQuery.data?.items ?? []}
        selectedSupplierId={selectedSupplierId}
        isLoading={suppliersQuery.isLoading}
        onSelect={setSelectedSupplierId}
      />
    </div>
  );
}
