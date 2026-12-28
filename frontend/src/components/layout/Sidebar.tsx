import { NavLink } from 'react-router-dom';
import {
  Building2,
  CheckSquare,
  FileText,
  History,
  LayoutDashboard,
  ShieldAlert,
} from 'lucide-react';
import { cn } from '@/lib/utils';

interface NavItem {
  to: string;
  label: string;
  icon: React.ComponentType<{ className?: string }>;
  stageLabel?: string;
}

const NAV_ITEMS: NavItem[] = [
  { to: '/', label: 'Dashboard', icon: LayoutDashboard },
  { to: '/suppliers', label: 'Suppliers', icon: Building2 },
  { to: '/documents', label: 'Documents', icon: FileText, stageLabel: 'Stage 2' },
  { to: '/investigations', label: 'Investigations', icon: ShieldAlert, stageLabel: 'Stage 4' },
  { to: '/approvals', label: 'Approvals', icon: CheckSquare, stageLabel: 'Stage 6' },
  { to: '/audit', label: 'Audit', icon: History },
];

export function Sidebar() {
  return (
    <aside className="flex w-64 shrink-0 flex-col border-r border-slate-200 bg-white">
      <div className="flex h-16 items-center gap-3 border-b border-slate-200 px-5">
        <div className="flex h-9 w-9 items-center justify-center rounded-lg bg-slate-900 text-sm font-bold text-white">
          OR
        </div>
        <div>
          <p className="text-sm font-semibold tracking-tight text-slate-900">ORBIT</p>
          <p className="text-xs text-slate-500">Evidence Intelligence</p>
        </div>
      </div>

      <nav aria-label="Primary Navigation" className="flex-1 space-y-1 p-3">
        {NAV_ITEMS.map((item) => {
          const Icon = item.icon;
          return (
            <NavLink
              key={item.to}
              to={item.to}
              end={item.to === '/'}
              className={({ isActive }) =>
                cn(
                  'flex items-center justify-between rounded-lg px-3 py-2 text-sm font-medium transition-colors',
                  isActive
                    ? 'bg-slate-900 text-white'
                    : 'text-slate-600 hover:bg-slate-100 hover:text-slate-900',
                )
              }
            >
              <span className="flex items-center gap-2.5">
                <Icon className="h-4 w-4" />
                <span>{item.label}</span>
              </span>
              {item.stageLabel ? (
                <span className="rounded bg-slate-200/70 px-1.5 py-0.5 text-[10px] font-semibold text-slate-600">
                  {item.stageLabel}
                </span>
              ) : null}
            </NavLink>
          );
        })}
      </nav>

      <div className="border-t border-slate-200 p-4 text-xs text-slate-500">
        <p className="font-medium text-slate-700">Stage 1 Local Foundation</p>
        <p className="mt-0.5">Auth deferred to Stage 6 (Cognito)</p>
      </div>
    </aside>
  );
}
