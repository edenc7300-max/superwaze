'use client';
import React, { useEffect, useState } from 'react';
import { chainsApi } from '../../lib/api';
import type { ChainRegistryEntry } from '../../types/api';

const STATUS_FALLBACK = { label: 'לא ידוע', cls: 'bg-slate-800 text-slate-400 border border-slate-600' };
const STATUS_LABEL: Record<string, { label: string; cls: string }> = {
  supported: { label: 'פעיל',    cls: 'bg-green-900/60 text-green-300 border border-green-700' },
  partial:   { label: 'חלקי',    cls: 'bg-yellow-900/60 text-yellow-300 border border-yellow-700' },
  blocked:   { label: 'חסום',    cls: 'bg-red-900/60 text-red-300 border border-red-700' },
  unknown:   STATUS_FALLBACK,
};
function getStatus(s: string) { return STATUS_LABEL[s] ?? STATUS_FALLBACK; }

const SOURCE_LABEL: Record<string, string> = {
  cerberus_open:       'Cerberus פתוח',
  publishedprices:     'publishedprices.co.il',
  laibcatalog_webforms:'laibcatalog WebForms',
  carrefour_spa:       'Carrefour SPA',
  unknown:             'לא ידוע',
};

function fmt(n: number): string {
  if (n === 0) return '—';
  if (n >= 1_000_000) return (n / 1_000_000).toFixed(1) + 'M';
  if (n >= 1_000) return (n / 1_000).toFixed(0) + 'K';
  return String(n);
}

function fmtDate(s: string | null): string {
  if (!s) return '—';
  try { return new Date(s).toLocaleDateString('he-IL', { day: '2-digit', month: '2-digit', year: '2-digit' }); }
  catch { return '—'; }
}

export default function CoveragePage() {
  const [chains, setChains] = useState<ChainRegistryEntry[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState('');

  useEffect(() => {
    chainsApi.list()
      .then(setChains)
      .catch(() => setError('שגיאה בטעינת נתוני הרשתות'))
      .finally(() => setLoading(false));
  }, []);

  const supported   = chains.filter((c) => c.status === 'supported');
  const partial     = chains.filter((c) => c.status === 'partial');
  const blocked     = chains.filter((c) => c.status === 'blocked' || c.status === 'unknown');
  const totalStores = chains.reduce((s, c) => s + c.storesCount, 0);
  const totalPrices = chains.reduce((s, c) => s + c.pricesCount, 0);
  const totalPromos = chains.reduce((s, c) => s + c.promotionsCount, 0);

  return (
    <div className="min-h-screen bg-sw-navy" dir="rtl">
      {/* Header */}
      <header className="sticky top-0 z-40 bg-sw-navy/80 backdrop-blur border-b border-sw-border">
        <div className="max-w-5xl mx-auto px-4 h-14 flex items-center justify-between">
          <span className="font-black text-lg text-sw-text tracking-tight">
            Super<span className="text-sw-green">Waze</span>
          </span>
          <span className="text-sm text-sw-muted">כיסוי נתונים</span>
        </div>
      </header>

      <main className="max-w-5xl mx-auto px-4 pb-10 pt-6 space-y-6">
        {/* Title */}
        <div>
          <h1 className="text-2xl font-bold text-sw-text">כיסוי שקיפות מחירים</h1>
          <p className="text-sw-muted mt-1 text-sm">
            נתוני מחירים אמיתיים בלבד — מפורטל הממשלתי וממערכת publishedprices.co.il
          </p>
        </div>

        {/* Summary cards */}
        {!loading && !error && (
          <div className="grid grid-cols-2 sm:grid-cols-4 gap-3">
            {[
              { label: 'רשתות פעילות', value: supported.length, sub: `מתוך ${chains.length}`, color: 'text-green-400' },
              { label: 'סניפים', value: fmt(totalStores), sub: 'בלי דמו', color: 'text-sw-text' },
              { label: 'שורות מחיר', value: fmt(totalPrices), sub: 'store_prices_latest', color: 'text-sw-text' },
              { label: 'מבצעים פעילים', value: fmt(totalPromos), sub: 'promotions', color: 'text-sw-text' },
            ].map((c) => (
              <div key={c.label} className="bg-sw-surface rounded-xl p-4 border border-sw-border">
                <div className={`text-2xl font-bold ${c.color}`}>{c.value}</div>
                <div className="text-sw-text text-sm font-semibold mt-0.5">{c.label}</div>
                <div className="text-sw-muted text-xs mt-0.5">{c.sub}</div>
              </div>
            ))}
          </div>
        )}

        {loading && (
          <div className="space-y-2">
            {[1,2,3,4,5].map((i) => (
              <div key={i} className="h-12 bg-sw-surface rounded-lg animate-pulse" />
            ))}
          </div>
        )}

        {error && (
          <div className="bg-red-900/40 border border-red-700 rounded-xl p-4 text-red-300 text-sm">{error}</div>
        )}

        {!loading && !error && (
          <>
            {/* Supported chains */}
            <Section title="רשתות מיובאות" badge={`${supported.length}`} badgeCls="bg-green-900/60 text-green-300">
              <Table chains={supported} />
            </Section>

            {/* Partial */}
            {partial.length > 0 && (
              <Section title="חלקי / בעבודה" badge={`${partial.length}`} badgeCls="bg-yellow-900/60 text-yellow-300">
                <Table chains={partial} showBlocker />
              </Section>
            )}

            {/* Blocked / unknown */}
            {blocked.length > 0 && (
              <Section title="חסום / לא ידוע" badge={`${blocked.length}`} badgeCls="bg-slate-700 text-slate-400">
                <Table chains={blocked} showBlocker />
              </Section>
            )}
          </>
        )}
      </main>
    </div>
  );
}

function Section({ title, badge, badgeCls, children }: {
  title: string; badge: string; badgeCls: string; children: React.ReactNode;
}) {
  return (
    <div>
      <div className="flex items-center gap-2 mb-3">
        <h2 className="text-base font-bold text-sw-text">{title}</h2>
        <span className={`text-xs font-semibold px-2 py-0.5 rounded-full ${badgeCls}`}>{badge}</span>
      </div>
      {children}
    </div>
  );
}

function Table({ chains, showBlocker = false }: { chains: ChainRegistryEntry[]; showBlocker?: boolean }) {
  return (
    <div className="overflow-x-auto rounded-xl border border-sw-border">
      <table className="w-full text-sm text-right">
        <thead>
          <tr className="border-b border-sw-border bg-sw-surface/80">
            <th className="px-3 py-2 font-semibold text-sw-muted">רשת</th>
            <th className="px-3 py-2 font-semibold text-sw-muted">סטטוס</th>
            <th className="px-3 py-2 font-semibold text-sw-muted">מקור</th>
            <th className="px-3 py-2 font-semibold text-sw-muted text-left">סניפים</th>
            <th className="px-3 py-2 font-semibold text-sw-muted text-left">מוצרים</th>
            <th className="px-3 py-2 font-semibold text-sw-muted text-left">מחירים</th>
            <th className="px-3 py-2 font-semibold text-sw-muted text-left">מבצעים</th>
            <th className="px-3 py-2 font-semibold text-sw-muted text-left">עדכון אחרון</th>
          </tr>
        </thead>
        <tbody>
          {chains.map((c) => {
            const st = getStatus(c.status);
            return (
              <React.Fragment key={c.chainId}>
                <tr className="border-b border-sw-border/50 hover:bg-sw-surface/40 transition-colors">
                  <td className="px-3 py-2.5 font-medium text-sw-text">{c.chainName}</td>
                  <td className="px-3 py-2.5">
                    <span className={`text-xs font-semibold px-2 py-0.5 rounded-full ${st.cls}`}>{st.label}</span>
                  </td>
                  <td className="px-3 py-2.5 text-sw-muted text-xs">{SOURCE_LABEL[c.sourceType ?? 'unknown'] ?? c.sourceType ?? '—'}</td>
                  <td className="px-3 py-2.5 text-left text-sw-text">{fmt(c.storesCount)}</td>
                  <td className="px-3 py-2.5 text-left text-sw-text">{fmt(c.productsCount)}</td>
                  <td className="px-3 py-2.5 text-left text-sw-text font-medium">{fmt(c.pricesCount)}</td>
                  <td className="px-3 py-2.5 text-left text-sw-text">{fmt(c.promotionsCount)}</td>
                  <td className="px-3 py-2.5 text-left text-sw-muted text-xs">{fmtDate(c.lastImportAt)}</td>
                </tr>
                {showBlocker && c.blockerReason && (
                  <tr className="border-b border-sw-border/30 bg-sw-surface/20">
                    <td colSpan={8} className="px-4 pb-2.5 text-xs text-sw-muted leading-relaxed">
                      <span className="font-semibold text-yellow-400">חסם: </span>
                      {c.blockerReason}
                    </td>
                  </tr>
                )}
              </React.Fragment>
            );
          })}
        </tbody>
      </table>
    </div>
  );
}
