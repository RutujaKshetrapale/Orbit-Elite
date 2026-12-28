import { Badge } from '@/components/ui/badge';
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card';

interface PlaceholderPageProps {
  title: string;
  stage: string;
  description: string;
  plannedCapabilities: string[];
}

export function PlaceholderPage({
  title,
  stage,
  description,
  plannedCapabilities,
}: PlaceholderPageProps) {
  return (
    <div className="space-y-6">
      <div className="flex items-center gap-3">
        <h2 className="text-2xl font-semibold tracking-tight text-slate-900">{title}</h2>
        <Badge variant="outline">Planned: {stage}</Badge>
      </div>

      <Card>
        <CardHeader>
          <CardTitle>Module Deferred Until {stage}</CardTitle>
          <CardDescription>{description}</CardDescription>
        </CardHeader>
        <CardContent>
          <ul className="space-y-2 text-sm text-slate-700">
            {plannedCapabilities.map((item) => (
              <li key={item}>• {item}</li>
            ))}
          </ul>
        </CardContent>
      </Card>
    </div>
  );
}
