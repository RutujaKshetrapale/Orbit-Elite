import { Badge } from '@/components/ui/badge';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card';
import type { AuditEvent, Supplier } from '@/types/orbit';

interface SupplierDetailCardProps {
  supplier: Supplier | null;
  auditEvents: AuditEvent[];
  isLoadingSupplier: boolean;
  isLoadingAudit: boolean;
}

export function SupplierDetailCard({
  supplier,
  auditEvents,
  isLoadingSupplier,
  isLoadingAudit,
}: SupplierDetailCardProps) {
  return (
    <Card>
      <CardHeader>
        <CardTitle>Supplier Details &amp; Audit Trail</CardTitle>
        <CardDescription>
          Live read from GET /api/v1/suppliers/&#123;id&#125; and GET /api/v1/audit-events
        </CardDescription>
      </CardHeader>
      <CardContent>
        {isLoadingSupplier ? (
          <p className="text-sm text-slate-500">Loading supplier details...</p>
        ) : !supplier ? (
          <p className="text-sm text-slate-500">
            Select a supplier row to view persisted details and audit history.
          </p>
        ) : (
          <div className="space-y-5">
            <dl className="grid grid-cols-1 gap-3 rounded-lg border border-slate-200 bg-slate-50/70 p-4 text-sm sm:grid-cols-2">
              <div>
                <dt className="text-xs font-medium text-slate-500">Supplier ID</dt>
                <dd className="mt-0.5 font-mono text-xs text-slate-900">{supplier.supplier_id}</dd>
              </div>
              <div>
                <dt className="text-xs font-medium text-slate-500">Legal Name</dt>
                <dd className="mt-0.5 font-medium text-slate-900">{supplier.legal_name}</dd>
              </div>
              <div>
                <dt className="text-xs font-medium text-slate-500">Country / Risk</dt>
                <dd className="mt-0.5 text-slate-800">
                  {supplier.country_code} · {supplier.risk_tier}
                </dd>
              </div>
              <div>
                <dt className="text-xs font-medium text-slate-500">Onboarding Status</dt>
                <dd className="mt-0.5">
                  <Badge variant="outline">{supplier.onboarding_status}</Badge>
                </dd>
              </div>
              <div>
                <dt className="text-xs font-medium text-slate-500">Tax ID</dt>
                <dd className="mt-0.5 text-slate-800">{supplier.tax_id ?? '—'}</dd>
              </div>
              <div>
                <dt className="text-xs font-medium text-slate-500">Registration Number</dt>
                <dd className="mt-0.5 text-slate-800">{supplier.registration_number ?? '—'}</dd>
              </div>
            </dl>

            <div>
              <h4 className="mb-2 text-xs font-semibold uppercase tracking-wider text-slate-500">
                Audit Events ({auditEvents.length})
              </h4>
              {isLoadingAudit ? (
                <p className="text-sm text-slate-500">Loading audit events...</p>
              ) : auditEvents.length === 0 ? (
                <p className="text-sm text-slate-500">
                  No audit events found yet for this supplier.
                </p>
              ) : (
                <ul className="space-y-2">
                  {auditEvents.map((evt) => (
                    <li
                      key={evt.event_id}
                      className="rounded-lg border border-slate-200 bg-white p-3 text-xs"
                    >
                      <div className="flex flex-wrap items-center justify-between gap-2">
                        <span className="font-semibold text-slate-900">{evt.action}</span>
                        <Badge variant="success">{evt.source_service}</Badge>
                      </div>
                      <p className="mt-1 text-slate-600">
                        Actor: {evt.actor_type} ({evt.actor_id}) · State:{' '}
                        {evt.previous_state ?? 'NONE'} → {evt.new_state ?? 'NONE'}
                      </p>
                      <p className="mt-1 font-mono text-[11px] text-slate-500">
                        Correlation: {evt.correlation_id}
                      </p>
                    </li>
                  ))}
                </ul>
              )}
            </div>
          </div>
        )}
      </CardContent>
    </Card>
  );
}
