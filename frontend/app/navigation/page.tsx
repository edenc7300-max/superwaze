'use client';

import { Suspense, useEffect, useState } from 'react';
import { useSearchParams } from 'next/navigation';
import { useAuth } from '../../hooks/useAuth';
import { AppShell } from '../../components/layout/AppShell';
import { Card, Badge, Skeleton } from '../../components/ui/index';
import { navApi } from '../../lib/api';
import { toast } from '../../state/uiStore';
import type { NavigationResponse, NavigationStep } from '../../types/api';

function NavigationPageInner() {
  useAuth();
  const params = useSearchParams();
  const storeId = Number(params.get('storeId') ?? 0);
  const listId = Number(params.get('listId') ?? 1);

  const [nav, setNav] = useState<NavigationResponse | null>(null);
  const [loading, setLoading] = useState(false);
  const [currentStep, setCurrentStep] = useState(0);

  useEffect(() => {
    if (!storeId) return;
    setLoading(true);
    navApi.getRoute(storeId, listId)
      .then(setNav)
      .catch(() => toast.error('שגיאה בטעינת המסלול'))
      .finally(() => setLoading(false));
  }, [storeId, listId]);

  if (!storeId) {
    return (
      <AppShell>
        <div className="flex flex-col items-center justify-center min-h-[60vh] gap-4 text-center">
          <div className="text-5xl">🧭</div>
          <h2 className="text-xl font-bold text-sw-text">בחר סניף קודם</h2>
          <p className="text-sw-muted text-sm">לך לדף ההשוואה ובחר סניף לניווט</p>
        </div>
      </AppShell>
    );
  }

  if (loading) {
    return (
      <AppShell>
        <Skeleton className="h-8 w-48 mb-4" />
        {[1, 2, 3].map((i) => <Skeleton key={i} className="h-24 w-full mb-3" />)}
      </AppShell>
    );
  }

  if (!nav) return <AppShell><div /></AppShell>;

  const step = nav.steps[currentStep];
  const isLast = currentStep === nav.steps.length - 1;

  return (
    <AppShell>
      <div className="mb-4">
        <h1 className="text-xl font-black text-sw-text">{nav.storeName}</h1>
        <p className="text-sw-muted text-sm">
          זמן הליכה משוער: {nav.estimatedWalkMinutes.toFixed(0)} דק׳ · {nav.steps.length} עצירות
        </p>
      </div>

      <div className="flex gap-1.5 mb-5 overflow-x-auto pb-1">
        {nav.steps.map((_, i) => (
          <button
            key={i}
            onClick={() => setCurrentStep(i)}
            className={`flex-shrink-0 transition-all duration-300 rounded-full ${
              i === currentStep
                ? 'w-8 h-3 bg-sw-green'
                : i < currentStep
                ? 'w-3 h-3 bg-sw-green/40'
                : 'w-3 h-3 bg-sw-surface-2'
            }`}
          />
        ))}
      </div>

      {step && (
        <Card glow className="mb-4">
          <div className="flex items-start justify-between mb-3">
            <div>
              <Badge variant="green">עצירה {step.stepNumber}/{nav.steps.length}</Badge>
              <h2 className="text-2xl font-black text-sw-text mt-2">{step.zoneName}</h2>
              <p className="text-sw-muted text-xs mt-0.5">~{step.walkSeconds} שניות הליכה</p>
            </div>
            <div className="text-4xl">{zoneIcon(step.zoneCode)}</div>
          </div>

          <div className="space-y-2">
            {step.items.map((item, i) => (
              <div key={i} className="flex items-center gap-2 py-2 border-b border-sw-border/50 last:border-0">
                <div className="w-5 h-5 rounded-full border-2 border-sw-border flex-shrink-0" />
                <span className="text-sw-text text-sm">{item}</span>
              </div>
            ))}
          </div>
        </Card>
      )}

      <div className="flex flex-col gap-2 mb-4">
        {nav.steps.map((s, i) => (
          <StepRow
            key={i}
            step={s}
            index={i}
            isCurrent={i === currentStep}
            isDone={i < currentStep}
            onClick={() => setCurrentStep(i)}
          />
        ))}
      </div>

      <div className="flex gap-2 fixed bottom-16 inset-x-0 px-4 max-w-2xl mx-auto left-0 right-0 pb-2">
        <button
          disabled={currentStep === 0}
          onClick={() => setCurrentStep((p) => p - 1)}
          className="flex-1 py-3 rounded-xl border border-sw-border text-sw-muted font-semibold disabled:opacity-30 hover:border-sw-green hover:text-sw-green transition-all"
        >
          הקודם
        </button>
        <button
          onClick={() => {
            if (isLast) toast.success('סיימת! לך לקופה');
            else setCurrentStep((p) => p + 1);
          }}
          className="flex-1 py-3 rounded-xl bg-sw-green text-sw-navy font-black hover:bg-sw-green-dark active:scale-[0.98] transition-all"
        >
          {isLast ? 'סיום' : 'הבא'}
        </button>
      </div>
    </AppShell>
  );
}

function StepRow({ step, index: _index, isCurrent, isDone, onClick }: {
  step: NavigationStep;
  index: number;
  isCurrent: boolean;
  isDone: boolean;
  onClick: () => void;
}) {
  return (
    <button
      onClick={onClick}
      className={`w-full text-right flex items-center gap-3 px-3 py-2.5 rounded-xl border transition-all ${
        isCurrent
          ? 'border-sw-green/40 bg-sw-green/5'
          : isDone
          ? 'border-sw-border opacity-50'
          : 'border-sw-border hover:border-sw-border/80'
      }`}
    >
      <span className={`text-lg ${isDone ? 'opacity-40' : ''}`}>{zoneIcon(step.zoneCode)}</span>
      <div className="flex-1">
        <p className={`text-sm font-semibold ${isCurrent ? 'text-sw-green' : 'text-sw-text'}`}>
          {step.zoneName}
        </p>
        <p className="text-xs text-sw-muted">{step.items.length} פריטים</p>
      </div>
      {isDone && <span className="text-sw-green text-sm">✓</span>}
      {isCurrent && <span className="text-sw-green text-sm">←</span>}
    </button>
  );
}

function zoneIcon(code: string): string {
  const icons: Record<string, string> = {
    PRODUCE: '🥦', DAIRY: '🥛', BAKERY: '🍞',
    MEAT: '🥩', FROZEN: '🧊', BEVERAGES: '🧃',
    SNACKS: '🍿', HOUSEHOLD: '🧹', CHECKOUT: '🛒',
  };
  return icons[code.toUpperCase()] ?? '📦';
}

export default function NavigationPage() {
  return <Suspense><NavigationPageInner /></Suspense>;
}
