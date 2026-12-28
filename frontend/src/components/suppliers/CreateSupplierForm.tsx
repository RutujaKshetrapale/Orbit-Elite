import { useState } from 'react';
import { Alert } from '@/components/ui/alert';
import { Button } from '@/components/ui/button';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card';
import { Input, Label, Select } from '@/components/ui/input';
import { OrbitApiError } from '@/lib/api';
import type { CreateSupplierRequest, CreateSupplierResult, RiskTier } from '@/types/orbit';

interface CreateSupplierFormProps {
  isSubmitting: boolean;
  error: Error | null;
  lastResult: CreateSupplierResult | null;
  onSubmit: (payload: CreateSupplierRequest) => Promise<void>;
}

export function CreateSupplierForm({
  isSubmitting,
  error,
  lastResult,
  onSubmit,
}: CreateSupplierFormProps) {
  const [legalName, setLegalName] = useState('');
  const [countryCode, setCountryCode] = useState('US');
  const [taxId, setTaxId] = useState('');
  const [registrationNumber, setRegistrationNumber] = useState('');
  const [riskTier, setRiskTier] = useState<RiskTier>('MEDIUM');
  const [localValidationError, setLocalValidationError] = useState<string | null>(null);

  async function handleSubmit(event: React.FormEvent<HTMLFormElement>) {
    event.preventDefault();
    setLocalValidationError(null);

    const trimmedName = legalName.trim();
    const normalizedCountry = countryCode.trim().toUpperCase();

    if (trimmedName.length < 2) {
      setLocalValidationError('Legal name must be at least 2 characters.');
      return;
    }

    if (!/^[A-Z]{2}$/.test(normalizedCountry)) {
      setLocalValidationError('Country code must be a 2-letter ISO code (e.g., US, IN, GB).');
      return;
    }

    await onSubmit({
      legal_name: trimmedName,
      country_code: normalizedCountry,
      tax_id: taxId.trim() ? taxId.trim() : null,
      registration_number: registrationNumber.trim() ? registrationNumber.trim() : null,
      risk_tier: riskTier,
    });

    setLegalName('');
    setTaxId('');
    setRegistrationNumber('');
  }

  const apiError = error instanceof OrbitApiError ? error : null;

  return (
    <Card>
      <CardHeader>
        <CardTitle>Register Supplier</CardTitle>
        <CardDescription>
          Persists to SupplierService (DynamoDB Local) and emits an append-only AuditEvent via gRPC.
        </CardDescription>
      </CardHeader>
      <CardContent>
        <form onSubmit={handleSubmit} className="space-y-4">
          {localValidationError ? (
            <Alert variant="destructive">{localValidationError}</Alert>
          ) : null}

          {error ? (
            <Alert variant="destructive">
              <p className="font-semibold">
                {apiError ? `${apiError.code}: ${apiError.message}` : error.message}
              </p>
              {apiError?.correlationId ? (
                <p className="mt-1 text-xs opacity-90">Correlation ID: {apiError.correlationId}</p>
              ) : null}
              {apiError?.details && apiError.details.length > 0 ? (
                <ul className="mt-1 list-disc pl-4 text-xs">
                  {apiError.details.map((d, idx) => (
                    <li key={`${d.field}-${idx}`}>
                      {d.field}: {d.issue}
                    </li>
                  ))}
                </ul>
              ) : null}
            </Alert>
          ) : null}

          {lastResult ? (
            <Alert variant={lastResult.auditStatus === 'RECORDED' ? 'success' : 'warning'}>
              <p className="font-medium">
                Created {lastResult.supplier.legal_name} ({lastResult.supplier.supplier_id})
              </p>
              <p className="mt-1 text-xs">
                Audit Status: <span className="font-semibold">{lastResult.auditStatus}</span> ·
                Correlation ID: <span className="font-mono">{lastResult.correlationId}</span>
              </p>
            </Alert>
          ) : null}

          <div className="space-y-1.5">
            <Label htmlFor="legal-name">Legal Name</Label>
            <Input
              id="legal-name"
              placeholder="Acme Global Logistics Ltd"
              value={legalName}
              onChange={(e) => setLegalName(e.target.value)}
              required
            />
          </div>

          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
            <div className="space-y-1.5">
              <Label htmlFor="country-code">Country Code (ISO-2)</Label>
              <Input
                id="country-code"
                placeholder="US"
                maxLength={2}
                value={countryCode}
                onChange={(e) => setCountryCode(e.target.value.toUpperCase())}
                required
              />
            </div>

            <div className="space-y-1.5">
              <Label htmlFor="risk-tier">Risk Tier</Label>
              <Select
                id="risk-tier"
                value={riskTier}
                onChange={(e) => setRiskTier(e.target.value as RiskTier)}
              >
                <option value="LOW">LOW</option>
                <option value="MEDIUM">MEDIUM</option>
                <option value="HIGH">HIGH</option>
              </Select>
            </div>
          </div>

          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
            <div className="space-y-1.5">
              <Label htmlFor="tax-id">Tax ID (optional)</Label>
              <Input
                id="tax-id"
                placeholder="EIN / VAT / GSTIN"
                value={taxId}
                onChange={(e) => setTaxId(e.target.value)}
              />
            </div>

            <div className="space-y-1.5">
              <Label htmlFor="registration-number">Registration Number (optional)</Label>
              <Input
                id="registration-number"
                placeholder="REG-102938"
                value={registrationNumber}
                onChange={(e) => setRegistrationNumber(e.target.value)}
              />
            </div>
          </div>

          <Button type="submit" disabled={isSubmitting} className="w-full sm:w-auto">
            {isSubmitting ? 'Creating Supplier...' : 'Create Supplier'}
          </Button>
        </form>
      </CardContent>
    </Card>
  );
}
