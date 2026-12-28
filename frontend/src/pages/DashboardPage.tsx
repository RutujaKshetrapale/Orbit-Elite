import { useQuery } from '@tanstack/react-query';
import { Link } from 'react-router-dom';
import { ArrowRight, CheckCircle2, XCircle } from 'lucide-react';
import { Badge } from '@/components/ui/badge';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card';
import { fetchServiceHealth, listSuppliers } from '@/lib/api';

export function DashboardPage() {
  const supplierHealth = useQuery({
    queryKey: ['health', 'supplier'],
    queryFn: () => fetchServiceHealth('supplier'),
    retry: false,
  });

  const auditHealth = useQuery({
    queryKey: ['health', 'audit'],
    queryFn: () => fetchServiceHealth('audit'),
    retry: false,
  });

  const suppliersQuery = useQuery({
    queryKey: ['suppliers', 'summary'],
    queryFn: () => listSuppliers(10),
    retry: false,
  });

  return (
    <div className="space-y-6">
      <div className="flex flex-wrap items-center justify-between gap-4">
        <div>
          <h2 className="text-2xl font-semibold tracking-tight text-slate-900">
            ORBIT Local Foundation
          </h2>
          <p className="mt-1 text-sm text-slate-600">
            Stage 1 vertical slice: SupplierService, AuditService, DynamoDB Local, and React SPA.
          </p>
        </div>

        <Link to="/suppliers">
          <Button>
            Open Suppliers Workspace
            <ArrowRight className="h-4 w-4" />
          </Button>
        </Link>
      </div>

      <div className="grid grid-cols-1 gap-4 md:grid-cols-3">
        <Card>
          <CardHeader>
            <CardTitle className="flex items-center justify-between">
              <span>Supplier Service</span>
              {supplierHealth.isSuccess ? (
                <CheckCircle2 className="h-4 w-4 text-emerald-600" />
              ) : (
                <XCircle className="h-4 w-4 text-slate-400" />
              )}
            </CardTitle>
            <CardDescription>.NET 10 LTS · REST + gRPC Client</CardDescription>
          </CardHeader>
          <CardContent>
            {supplierHealth.isSuccess ? (
              <Badge variant="success">
                {(supplierHealth.data.status ?? 'ok').toUpperCase()} ({supplierHealth.data.environment ?? 'Local'})
              </Badge>
            ) : supplierHealth.isLoading ? (
              <Badge variant="secondary">Checking...</Badge>
            ) : (
              <Badge variant="destructive">Offline / Unreachable</Badge>
            )}
          </CardContent>
        </Card>

        <Card>
          <CardHeader>
            <CardTitle className="flex items-center justify-between">
              <span>Audit Service</span>
              {auditHealth.isSuccess ? (
                <CheckCircle2 className="h-4 w-4 text-emerald-600" />
              ) : (
                <XCircle className="h-4 w-4 text-slate-400" />
              )}
            </CardTitle>
            <CardDescription>.NET 10 LTS · Append-Only Store</CardDescription>
          </CardHeader>
          <CardContent>
            {auditHealth.isSuccess ? (
              <Badge variant="success">
                {(auditHealth.data.status ?? 'ok').toUpperCase()} ({auditHealth.data.environment ?? 'Local'})
              </Badge>
            ) : auditHealth.isLoading ? (
              <Badge variant="secondary">Checking...</Badge>
            ) : (
              <Badge variant="destructive">Offline / Unreachable</Badge>
            )}
          </CardContent>
        </Card>

        <Card>
          <CardHeader>
            <CardTitle>Registered Suppliers</CardTitle>
            <CardDescription>Persisted in orbit-local-suppliers</CardDescription>
          </CardHeader>
          <CardContent>
            <p className="text-3xl font-semibold text-slate-900">
              {suppliersQuery.isSuccess ? suppliersQuery.data.items.length : '—'}
            </p>
          </CardContent>
        </Card>
      </div>

      <Card>
        <CardHeader>
          <CardTitle>Stage 1 Scope &amp; Roadmap Boundaries</CardTitle>
          <CardDescription>
            Implemented vs. deferred capabilities per the ORBIT architecture roadmap.
          </CardDescription>
        </CardHeader>
        <CardContent>
          <ul className="grid grid-cols-1 gap-2 text-sm text-slate-700 md:grid-cols-2">
            <li>• Implemented: Orbit.BuildingBlocks (gRPC, Correlation ID, Health, Errors)</li>
            <li>• Implemented: SupplierService + AuditService + DynamoDB Local</li>
            <li>• Deferred (Stage 2): DocumentService &amp; Presigned Upload Validation</li>
            <li>• Deferred (Stage 3–5): EvidenceService, Strands Agents, React Flow Graph</li>
            <li>• Deferred (Stage 6): PolicyService, RecommendationService, ApprovalService, Cognito</li>
            <li>• Deferred (Stage 7–8): AWS CDK (ap-south-1) &amp; Bedrock AgentCore</li>
          </ul>
        </CardContent>
      </Card>
    </div>
  );
}
