import { Badge } from '@/components/ui/badge';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card';
import type { RiskTier, Supplier } from '@/types/orbit';

interface SupplierListProps {
  suppliers: Supplier[];
  selectedSupplierId: string | null;
  isLoading: boolean;
  onSelect: (supplierId: string) => void;
}

function riskBadgeVariant(tier: RiskTier): 'success' | 'warning' | 'destructive' {
  switch (tier) {
    case 'LOW':
      return 'success';
    case 'MEDIUM':
      return 'warning';
    case 'HIGH':
      return 'destructive';
  }
}

export function SupplierList({
  suppliers,
  selectedSupplierId,
  isLoading,
  onSelect,
}: SupplierListProps) {
  return (
    <Card>
      <CardHeader>
        <CardTitle>Registered Suppliers</CardTitle>
        <CardDescription>
          Select a supplier to inspect its persisted profile and AuditService event trail.
        </CardDescription>
      </CardHeader>
      <CardContent>
        {isLoading ? (
          <p className="text-sm text-slate-500">Loading suppliers...</p>
        ) : suppliers.length === 0 ? (
          <p className="text-sm text-slate-500">
            No suppliers registered yet. Create one using the form to test the vertical slice.
          </p>
        ) : (
          <div className="overflow-x-auto">
            <table className="w-full border-collapse text-left text-sm">
              <thead>
                <tr className="border-b border-slate-200 text-xs uppercase tracking-wider text-slate-500">
                  <th className="py-2.5 pr-4 font-medium">Legal Name</th>
                  <th className="py-2.5 pr-4 font-medium">Country</th>
                  <th className="py-2.5 pr-4 font-medium">Risk Tier</th>
                  <th className="py-2.5 pr-4 font-medium">Status</th>
                  <th className="py-2.5 font-medium">Created</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100">
                {suppliers.map((supplier) => {
                  const isSelected = supplier.supplier_id === selectedSupplierId;
                  return (
                    <tr
                      key={supplier.supplier_id}
                      onClick={() => onSelect(supplier.supplier_id)}
                      className={`cursor-pointer transition-colors hover:bg-slate-50 ${
                        isSelected ? 'bg-slate-100/80' : ''
                      }`}
                    >
                      <td className="py-3 pr-4">
                        <p className="font-medium text-slate-900">{supplier.legal_name}</p>
                        <p className="font-mono text-xs text-slate-500">{supplier.supplier_id}</p>
                      </td>
                      <td className="py-3 pr-4 text-slate-700">{supplier.country_code}</td>
                      <td className="py-3 pr-4">
                        <Badge variant={riskBadgeVariant(supplier.risk_tier)}>
                          {supplier.risk_tier}
                        </Badge>
                      </td>
                      <td className="py-3 pr-4">
                        <Badge variant="outline">{supplier.onboarding_status}</Badge>
                      </td>
                      <td className="py-3 text-xs text-slate-500">
                        {new Date(supplier.created_at).toLocaleString()}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )}
      </CardContent>
    </Card>
  );
}
