import * as React from 'react';
import { cn } from '@/lib/utils';

interface AlertProps extends React.HTMLAttributes<HTMLDivElement> {
  variant?: 'default' | 'destructive' | 'warning' | 'success';
}

export function Alert({ className, variant = 'default', ...props }: AlertProps) {
  const styles: Record<NonNullable<AlertProps['variant']>, string> = {
    default: 'border-slate-200 bg-slate-50 text-slate-800',
    destructive: 'border-rose-200 bg-rose-50 text-rose-800',
    warning: 'border-amber-200 bg-amber-50 text-amber-800',
    success: 'border-emerald-200 bg-emerald-50 text-emerald-800',
  };

  return (
    <div
      role="alert"
      className={cn('rounded-lg border px-4 py-3 text-sm', styles[variant], className)}
      {...props}
    />
  );
}
