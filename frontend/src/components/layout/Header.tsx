import { Badge } from '@/components/ui/badge';

export function Header() {
  return (
    <header className="flex h-16 items-center justify-between border-b border-slate-200 bg-white px-6">
      <div>
        <h1 className="text-sm font-semibold text-slate-900">
          Enterprise Supplier Verification &amp; Governance
        </h1>
        <p className="text-xs text-slate-500">
          .NET 10 Microservices · DynamoDB Local · Zero AWS Spend
        </p>
      </div>

      <div className="flex items-center gap-2.5">
        <Badge variant="outline">ENV: LOCAL</Badge>
        <Badge variant="secondary">Actor: local-analyst</Badge>
      </div>
    </header>
  );
}
