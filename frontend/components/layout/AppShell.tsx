'use client';

import Link from 'next/link';
import { usePathname } from 'next/navigation';
import clsx from 'clsx';
import { ReactNode } from 'react';
import { ToastContainer } from '../ui/Toast';
import { ErrorBoundary } from '../ErrorBoundary';

const NAV = [
  { href: '/', icon: '🛒', label: 'רשימה' },
  { href: '/catalog', icon: '📦', label: 'קטלוג' },
  { href: '/predict', icon: '🏆', label: 'השוואה' },
  { href: '/profile', icon: '👤', label: 'פרופיל' },
];

export function AppShell({ children, wide = false }: { children: ReactNode; wide?: boolean }) {
  const pathname = usePathname();
  const width = wide ? 'max-w-5xl' : 'max-w-2xl';

  return (
    <div className="min-h-screen bg-sw-navy flex flex-col" dir="rtl">
      <ToastContainer />

      <header className="sticky top-0 z-40 bg-sw-navy/80 backdrop-blur border-b border-sw-border">
        <div className={`${width} mx-auto px-4 h-14 flex items-center justify-between`}>
          <span className="font-black text-lg text-sw-text tracking-tight">
            Super<span className="text-sw-green">Waze</span>
          </span>
          <div className="w-2 h-2 rounded-full bg-sw-green animate-pulse" title="מחובר" />
        </div>
      </header>

      <main className={`flex-1 ${width} mx-auto w-full px-4 pb-24 pt-4`}>
        <ErrorBoundary>
          {children}
        </ErrorBoundary>
      </main>

      <nav className="fixed bottom-0 inset-x-0 z-40 bg-sw-surface/95 backdrop-blur border-t border-sw-border">
        <div className="max-w-2xl mx-auto flex">
          {NAV.map(({ href, icon, label }) => {
            const active = pathname === href;
            return (
              <Link
                key={href}
                href={href}
                className={clsx(
                  'flex-1 flex flex-col items-center justify-center gap-0.5 py-3 text-xs font-semibold transition-colors',
                  active ? 'text-sw-green' : 'text-sw-muted hover:text-sw-text'
                )}
              >
                <span className="text-xl leading-none">{icon}</span>
                <span>{label}</span>
                {active && (
                  <span className="absolute bottom-0 w-8 h-0.5 bg-sw-green rounded-full" />
                )}
              </Link>
            );
          })}
        </div>
      </nav>
    </div>
  );
}
