import { ButtonHTMLAttributes, ReactNode } from 'react';
import clsx from 'clsx';
import { Spinner } from './index';

interface ButtonProps extends ButtonHTMLAttributes<HTMLButtonElement> {
  variant?: 'primary' | 'secondary' | 'ghost' | 'danger';
  size?: 'sm' | 'md' | 'lg';
  loading?: boolean;
  fullWidth?: boolean;
  children: ReactNode;
}

export function Button({
  variant = 'primary',
  size = 'md',
  loading = false,
  fullWidth = false,
  disabled,
  children,
  className,
  ...props
}: ButtonProps) {
  return (
    <button
      disabled={disabled || loading}
      className={clsx(
        'inline-flex items-center justify-center gap-2 rounded-xl font-bold transition-all duration-150',
        'focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-sw-green focus-visible:ring-offset-2 focus-visible:ring-offset-sw-navy',
        'disabled:opacity-50 disabled:cursor-not-allowed',
        {
          'bg-sw-green text-sw-navy hover:bg-sw-green-dark active:scale-[0.98]': variant === 'primary',
          'bg-sw-surface border border-sw-border text-sw-text hover:border-sw-green hover:text-sw-green': variant === 'secondary',
          'text-sw-muted hover:text-sw-text hover:bg-sw-surface': variant === 'ghost',
          'bg-red-500/10 border border-red-500/30 text-red-400 hover:bg-red-500/20': variant === 'danger',
          'px-3 py-1.5 text-sm': size === 'sm',
          'px-4 py-2.5 text-sm': size === 'md',
          'px-6 py-3.5 text-base': size === 'lg',
          'w-full': fullWidth,
        },
        className
      )}
      {...props}
    >
      {loading && <Spinner size="sm" />}
      {children}
    </button>
  );
}
