import { useQuery } from '@tanstack/react-query';
import { Alert } from '@/components/ui/alert';
import { Badge } from '@/components/ui/badge';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card';
import { listAuditEvents } from '@/lib/api';

export function AuditPage() {
  const auditQuery = useQuery({
    queryKey: ['audit-events', 'today'],
    queryFn: () => listAuditEvents({ limit: 50 }),
  });

  return (
    <div className="space-y-6">
      <div>
        <h2 className="text-2xl font-semibold tracking-tight text-slate-900">Audit Trail</h2>
        <p className="mt-1 text-sm text-slate-600">
          Append-only events persisted in orbit-local-audit-events (UTC date bucket query).
        </p>
      </div>

      {auditQuery.isError ? (
        <Alert variant="destructive">
          Unable to load audit events:{' '}
          {auditQuery.error instanceof Error ? auditQuery.error.message : 'Unknown error'}
        </Alert>
      ) : null}

      <Card>
        <CardHeader>
          <CardTitle>Recent Audit Events</CardTitle>
          <CardDescription>
            Each record stores correlation_id, actor context, and deterministic SHA-256 payload_hash.
          </CardDescription>
        </CardHeader>
        <CardContent>
          {auditQuery.isLoading ? (
            <p className="text-sm text-slate-500">Loading audit events...</p>
          ) : !auditQuery.data || auditQuery.data.items.length === 0 ? (
            <p className="text-sm text-slate-500">
              No audit events recorded for today yet. Create a supplier to emit SUPPLIER_CREATED.
            </p>
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full border-collapse text-left text-sm">
                <thead>
                  <tr className="border-b border-slate-200 text-xs uppercase tracking-wider text-slate-500">
                    <th className="py-2.5 pr-4 font-medium">Action</th>
                    <th className="py-2.5 pr-4 font-medium">Resource</th>
                    <th className="py-2.5 pr-4 font-medium">Source</th>
                    <th className="py-2.5 pr-4 font-medium">Correlation ID</th>
                    <th className="py-2.5 font-medium">Timestamp (UTC)</th>
                  </tr>
                </thead>
                <tbody className="divide-y divide-slate-100">
                  {auditQuery.data.items.map((evt) => (
                    <tr key={evt.event_id}>
                      <td className="py-3 pr-4 font-medium text-slate-900">{evt.action}</td>
                      <td className="py-3 pr-4 font-mono text-xs text-slate-700">
                        {evt.resource_type}/{evt.resource_id}
                      </td>
                      <td className="py-3 pr-4">
                        <Badge variant="outline">{evt.source_service}</Badge>
                      </td>
                      <td className="py-3 pr-4 font-mono text-xs text-slate-500">
                        {evt.correlation_id}
                      </td>
                      <td className="py-3 text-xs text-slate-500">
                        {new Date(evt.timestamp).toISOString()}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </CardContent>
      </Card>
    </div>
  );
}
