import { HTMLAttributes, InputHTMLAttributes, ReactNode } from 'react';
import clsx from 'clsx';

// ── Spinner ───────────────────────────────────────────────────
export function Spinner({ size = 'md' }: { size?: 'sm' | 'md' | 'lg' }) {
  const s = { sm: 'w-4 h-4', md: 'w-6 h-6', lg: 'w-8 h-8' }[size];
  return (
    <div
      className={clsx(s, 'border-2 border-sw-border border-t-sw-green rounded-full animate-spin')}
      aria-label="טוען..."
    />
  );
}

// ── Card ──────────────────────────────────────────────────────
interface CardProps extends HTMLAttributes<HTMLDivElement> {
  children: ReactNode;
  glow?: boolean;
  compact?: boolean;
}

export function Card({ children, glow, compact, className, ...props }: CardProps) {
  return (
    <div
      className={clsx(
        'bg-sw-surface border border-sw-border rounded-2xl',
        compact ? 'p-3' : 'p-4',
        glow && 'border-sw-green/40 shadow-[0_0_20px_rgba(34,197,94,0.08)]',
        className
      )}
      {...props}
    >
      {children}
    </div>
  );
}

// ── Badge ─────────────────────────────────────────────────────
type BadgeVariant = 'green' | 'yellow' | 'red' | 'blue' | 'neutral';

export function Badge({
  children,
  variant = 'neutral',
}: {
  children: ReactNode;
  variant?: BadgeVariant;
}) {
  const styles: Record<BadgeVariant, string> = {
    green: 'bg-sw-green/10 text-sw-green border-sw-green/20',
    yellow: 'bg-yellow-500/10 text-yellow-400 border-yellow-500/20',
    red: 'bg-red-500/10 text-red-400 border-red-500/20',
    blue: 'bg-blue-500/10 text-blue-400 border-blue-500/20',
    neutral: 'bg-sw-surface-2 text-sw-muted border-sw-border',
  };
  return (
    <span className={clsx('inline-flex items-center gap-1 px-2 py-0.5 rounded-full text-xs font-semibold border', styles[variant])}>
      {children}
    </span>
  );
}

// ── Skeleton ──────────────────────────────────────────────────
export function Skeleton({ className }: { className?: string }) {
  return (
    <div className={clsx('bg-sw-surface-2 rounded-lg animate-pulse', className)} />
  );
}

export function SkeletonCard() {
  return (
    <Card>
      <Skeleton className="h-5 w-2/3 mb-3" />
      <Skeleton className="h-4 w-1/2 mb-2" />
      <Skeleton className="h-4 w-full mb-2" />
      <Skeleton className="h-10 w-full mt-3" />
    </Card>
  );
}

// ── Input ─────────────────────────────────────────────────────
interface InputProps extends InputHTMLAttributes<HTMLInputElement> {
  label?: string;
  error?: string;
  icon?: ReactNode;
}

export function Input({ label, error, icon, className, ...props }: InputProps) {
  return (
    <div className="flex flex-col gap-1.5">
      {label && (
        <label className="text-sm font-medium text-sw-muted">{label}</label>
      )}
      <div className="relative">
        {icon && (
          <span className="absolute right-3 top-1/2 -translate-y-1/2 text-sw-muted">
            {icon}
          </span>
        )}
        <input
          className={clsx(
            'w-full bg-sw-surface border border-sw-border rounded-xl px-4 py-2.5',
            'text-sw-text placeholder:text-sw-muted',
            'focus:outline-none focus:border-sw-green transition-colors',
            icon && 'pr-10',
            error && 'border-red-500/50',
            className
          )}
          {...props}
        />
      </div>
      {error && <p className="text-xs text-red-400">{error}</p>}
    </div>
  );
}
