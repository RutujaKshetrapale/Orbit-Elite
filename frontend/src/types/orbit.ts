export type RiskTier = 'LOW' | 'MEDIUM' | 'HIGH';

export type SupplierStatus =
  | 'PROSPECT'
  | 'UNDER_REVIEW'
  | 'APPROVED'
  | 'REJECTED'
  | 'SUSPENDED';

export interface Supplier {
  supplier_id: string;
  legal_name: string;
  country_code: string;
  tax_id: string | null;
  registration_number: string | null;
  risk_tier: RiskTier;
  onboarding_status: SupplierStatus;
  created_at: string;
}

export interface CreateSupplierRequest {
  legal_name: string;
  country_code: string;
  tax_id: string | null;
  registration_number: string | null;
  risk_tier: RiskTier;
}

export interface PagedResponse<T> {
  items: T[];
  next_cursor: string | null;
  limit: number;
}

export interface AuditEvent {
  event_id: string;
  correlation_id: string;
  actor_type: 'USER' | 'SYSTEM' | 'AGENT' | 'POLICY_ENGINE' | 'EVENT_INTEGRATION';
  actor_id: string;
  actor_role: string | null;
  source_service: string;
  action: string;
  resource_type: string;
  resource_id: string;
  previous_state: string | null;
  new_state: string | null;
  payload_hash: string;
  timestamp: string;
}

export interface ApiErrorDetail {
  field: string;
  issue: string;
}

export interface ApiErrorResponse {
  error: {
    code: string;
    message: string;
    details?: ApiErrorDetail[] | null;
  };
  correlation_id: string;
  timestamp: string;
}

export interface ServiceHealth {
  status: 'ok' | 'degraded';
  service: string;
  environment: string;
  version: string;
}

export interface CreateSupplierResult {
  supplier: Supplier;
  correlationId: string;
  auditStatus: string;
}
