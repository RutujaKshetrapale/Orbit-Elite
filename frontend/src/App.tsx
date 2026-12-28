import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { BrowserRouter, Route, Routes } from 'react-router-dom';
import { AppLayout } from '@/components/layout/AppLayout';
import { AuditPage } from '@/pages/AuditPage';
import { DashboardPage } from '@/pages/DashboardPage';
import { PlaceholderPage } from '@/pages/PlaceholderPage';
import { SuppliersPage } from '@/pages/SuppliersPage';

const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 10_000,
      refetchOnWindowFocus: false,
    },
  },
});

export function AppRoutes() {
  return (
    <Routes>
      <Route element={<AppLayout />}>
        <Route path="/" element={<DashboardPage />} />
        <Route path="/suppliers" element={<SuppliersPage />} />
        <Route
          path="/documents"
          element={
            <PlaceholderPage
              title="Documents"
              stage="Stage 2"
              description="DocumentService ingestion, presigned upload URLs, magic-byte validation, and version chains."
              plannedCapabilities={[
                'Presigned upload URLs with MIME and 25 MB limit enforcement',
                'SHA-256 checksum deduplication and version chains (VER#000N)',
                'Sanitized artifact extraction and inline PDF citation drawer',
              ]}
            />
          }
        />
        <Route
          path="/investigations"
          element={
            <PlaceholderPage
              title="Investigations"
              stage="Stage 4–5"
              description="InvestigationService Dossier BFF, Python Strands agents (MockBedrockModel locally), and React Flow Evidence Graph."
              plannedCapabilities={[
                'Multi-agent investigation execution with XML prompt-injection isolation',
                'EvidenceService deterministic normalizers and cross-document discrepancy edges',
                'Interactive React Flow Evidence Relationship Graph',
              ]}
            />
          }
        />
        <Route
          path="/approvals"
          element={
            <PlaceholderPage
              title="Approvals"
              stage="Stage 6"
              description="PolicyService deterministic evaluation, RecommendationService guards, and ApprovalService RBAC + SoD governance."
              plannedCapabilities={[
                'Deterministic PolicyService outcomes (ELIGIBLE, HUMAN_REVIEW, ADDITIONAL_EVIDENCE, BLOCKED)',
                'Segregation of Duties (SoD) and Cognito JWT RBAC enforcement',
                '409 Conflict protection blocking approval on BLOCKED_BY_POLICY cases',
              ]}
            />
          }
        />
        <Route path="/audit" element={<AuditPage />} />
      </Route>
    </Routes>
  );
}

export function App() {
  return (
    <QueryClientProvider client={queryClient}>
      <BrowserRouter>
        <AppRoutes />
      </BrowserRouter>
    </QueryClientProvider>
  );
}

export default App;
