'use client';
import { useUiStore } from '../../state/uiStore';
import clsx from 'clsx';

const icons = {
  success: '✓',
  error: '✕',
  warning: '⚠',
  info: 'ℹ',
};

const colors = {
  success: 'border-sw-green/40 bg-sw-green/10 text-sw-green',
  error: 'border-red-500/40 bg-red-500/10 text-red-400',
  warning: 'border-yellow-500/40 bg-yellow-500/10 text-yellow-400',
  info: 'border-blue-500/40 bg-blue-500/10 text-blue-400',
};

export function ToastContainer() {
  const { toasts, removeToast } = useUiStore();

  return (
    <div
      className="fixed top-4 left-1/2 -translate-x-1/2 z-50 flex flex-col gap-2 w-full max-w-sm px-4"
      dir="rtl"
    >
      {toasts.map((t) => (
        <div
          key={t.id}
          className={clsx(
            'flex items-center gap-3 px-4 py-3 rounded-xl border text-sm font-medium',
            'shadow-xl backdrop-blur-sm',
            'animate-in slide-in-from-top-2 duration-200',
            colors[t.type]
          )}
          onClick={() => removeToast(t.id)}
          role="alert"
        >
          <span className="text-base">{icons[t.type]}</span>
          <span className="flex-1">{t.message}</span>
          <button className="opacity-60 hover:opacity-100 text-xs">✕</button>
        </div>
      ))}
    </div>
  );
}
