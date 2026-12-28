import type {
  ApiErrorResponse,
  AuditEvent,
  CreateSupplierRequest,
  CreateSupplierResult,
  PagedResponse,
  ServiceHealth,
  Supplier,
} from '@/types/orbit';

const SUPPLIER_API_BASE = (import.meta.env.VITE_SUPPLIER_API_URL as string | undefined) ?? '';
const AUDIT_API_BASE = (import.meta.env.VITE_AUDIT_API_URL as string | undefined) ?? '';

export class OrbitApiError extends Error {
  public readonly status: number;
  public readonly code: string;
  public readonly correlationId?: string;
  public readonly details?: Array<{ field: string; issue: string }>;

  constructor(
    status: number,
    code: string,
    message: string,
    correlationId?: string,
    details?: Array<{ field: string; issue: string }>,
  ) {
    super(message);
    this.name = 'OrbitApiError';
    this.status = status;
    this.code = code;
    this.correlationId = correlationId;
    this.details = details;
  }
}

export function createCorrelationId(): string {
  if (typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function') {
    return crypto.randomUUID();
  }
  return `corr-${Date.now()}-${Math.random().toString(16).slice(2, 10)}`;
}

async function parseJsonOrThrow<T>(response: Response): Promise<T> {
  if (!response.ok) {
    let payload: ApiErrorResponse | null = null;
    try {
      payload = (await response.json()) as ApiErrorResponse;
    } catch {
      payload = null;
    }

    throw new OrbitApiError(
      response.status,
      payload?.error?.code ?? 'HTTP_ERROR',
      payload?.error?.message ?? `Request failed with status ${response.status}`,
      payload?.correlation_id ?? response.headers.get('X-Correlation-ID') ?? undefined,
      payload?.error?.details ?? undefined,
    );
  }

  return (await response.json()) as T;
}

export async function listSuppliers(limit = 25): Promise<PagedResponse<Supplier>> {
  const correlationId = createCorrelationId();
  const response = await fetch(`${SUPPLIER_API_BASE}/api/v1/suppliers?limit=${limit}`, {
    headers: {
      'X-Correlation-ID': correlationId,
    },
  });
  return parseJsonOrThrow<PagedResponse<Supplier>>(response);
}

export async function getSupplierById(supplierId: string): Promise<Supplier> {
  const correlationId = createCorrelationId();
  const response = await fetch(
    `${SUPPLIER_API_BASE}/api/v1/suppliers/${encodeURIComponent(supplierId)}`,
    {
      headers: {
        'X-Correlation-ID': correlationId,
      },
    },
  );
  return parseJsonOrThrow<Supplier>(response);
}

export async function createSupplier(
  payload: CreateSupplierRequest,
  idempotencyKey?: string,
): Promise<CreateSupplierResult> {
  const correlationId = createCorrelationId();
  const resolvedIdempotency = idempotencyKey ?? createCorrelationId();

  const response = await fetch(`${SUPPLIER_API_BASE}/api/v1/suppliers`, {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      'X-Correlation-ID': correlationId,
      'Idempotency-Key': resolvedIdempotency,
      'X-Actor-Id': 'local-analyst',
    },
    body: JSON.stringify(payload),
  });

  const supplier = await parseJsonOrThrow<Supplier>(response);
  return {
    supplier,
    correlationId: response.headers.get('X-Correlation-ID') ?? correlationId,
    auditStatus: response.headers.get('X-Audit-Status') ?? 'UNKNOWN',
  };
}

export async function listAuditEvents(params?: {
  resourceType?: string;
  resourceId?: string;
  limit?: number;
}): Promise<PagedResponse<AuditEvent>> {
  const correlationId = createCorrelationId();
  const search = new URLSearchParams();
  if (params?.resourceType && params?.resourceId) {
    search.set('resource_type', params.resourceType);
    search.set('resource_id', params.resourceId);
  }
  search.set('limit', String(params?.limit ?? 25));

  const response = await fetch(`${AUDIT_API_BASE}/api/v1/audit-events?${search.toString()}`, {
    headers: {
      'X-Correlation-ID': correlationId,
    },
  });
  return parseJsonOrThrow<PagedResponse<AuditEvent>>(response);
}

export async function fetchServiceHealth(service: 'supplier' | 'audit'): Promise<ServiceHealth> {
  const url =
    service === 'supplier'
      ? SUPPLIER_API_BASE
        ? `${SUPPLIER_API_BASE}/api/v1/health`
        : '/proxy/supplier-health'
      : AUDIT_API_BASE
        ? `${AUDIT_API_BASE}/api/v1/health`
        : '/proxy/audit-health';

  const response = await fetch(url);
  return parseJsonOrThrow<ServiceHealth>(response);
}
