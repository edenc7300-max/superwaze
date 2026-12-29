'use client';
import { useEffect, useState, useCallback } from 'react';
import { useRouter } from 'next/navigation';
import { useAuth } from '../../../hooks/useAuth';
import { AppShell } from '../../../components/layout/AppShell';
import { Card, Badge, Skeleton } from '../../../components/ui/index';
import { Button } from '../../../components/ui/Button';
import { toast } from '../../../state/uiStore';
import { productsApi, listApi, storesApi } from '../../../lib/api';
import type { ProductPrices } from '../../../types/api';

export default function ProductDetailPage({ params }: { params: { id: string } }) {
  useAuth();
  const productId = Number(params.id);
  const router = useRouter();
  const [data, setData] = useState<ProductPrices | null>(null);
  const [loading, setLoading] = useState(true);
  const [adding, setAdding] = useState(false);
  const [cities, setCities] = useState<string[]>([]);
  const [cityFilter, setCityFilter] = useState('');
  const [qty, setQty] = useState(1);

  const load = useCallback((city: string) => {
    setLoading(true);
    productsApi.prices(productId, city || undefined, 60)
      .then((d) => {
        setData(d);
        // default the add-quantity step to weighted unit
        setQty(d.product.isWeighted ? 0.5 : 1);
      })
      .catch(() => toast.error('שגיאה בטעינת המוצר'))
      .finally(() => setLoading(false));
  }, [productId]);

  useEffect(() => {
    if (!Number.isFinite(productId)) { setLoading(false); return; }
    load('');
    storesApi.cities().then((list) => setCities(list.map((c) => c.city))).catch(() => {});
  }, [productId, load]);

  function onCityChange(c: string) { setCityFilter(c); load(c); }

  async function handleAddToList() {
    if (!data) return;
    setAdding(true);
    try {
      const lists = await listApi.getLists();
      const listId = lists.length > 0 ? lists[0]!.listId : (await listApi.createList('הרשימה שלי')).listId;
      await listApi.addItem(listId, productId, qty);
      toast.success(`${data.product.productName} (${qty}) נוסף לרשימה`);
    } catch { toast.error('שגיאה בהוספה לרשימה'); }
    finally { setAdding(false); }
  }

  if (loading && !data) {
    return (
      <AppShell>
        <Skeleton className="h-7 w-2/3 mb-4" />
        <Skeleton className="h-24 w-full rounded-2xl mb-3" />
        <Skeleton className="h-40 w-full rounded-2xl" />
      </AppShell>
    );
  }

  if (!data) {
    return (
      <AppShell>
        <button onClick={() => router.back()} className="text-sw-muted text-sm mb-4">← חזרה</button>
        <Card><p className="text-sw-text">המוצר לא נמצא.</p></Card>
      </AppShell>
    );
  }

  const { product, unit, storeCount, minPrice, maxPrice, avgPrice, gapAmount, gapPct, cheapest, byChain, stores } = data;
  const spread = gapAmount ?? ((minPrice != null && maxPrice != null) ? maxPrice - minPrice : 0);
  const fmtDate = (d?: string | null) => {
    if (!d) return null;
    const t = d.slice(0, 10).split('-'); // YYYY-MM-DD
    return t.length === 3 ? `${t[2]}/${t[1]}` : null;
  };
  const step = product.isWeighted ? 0.5 : 1;
  const dec = () => setQty((q) => Math.max(step, +(q - step).toFixed(2)));
  const inc = () => setQty((q) => +(q + step).toFixed(2));

  return (
    <AppShell>
      <button onClick={() => router.back()} className="text-sw-muted text-sm mb-3 hover:text-sw-text transition-colors">
        ← חזרה
      </button>

      {/* Product header */}
      <div className="mb-4">
        <h1 className="text-xl font-black text-sw-text">{product.productName}</h1>
        <div className="flex items-center gap-2 mt-1 flex-wrap">
          <span className="text-xs text-sw-muted font-mono-sw">{product.barcode}</span>
          {unit && unit !== 'unit' && <Badge variant="neutral">{unit}</Badge>}
          {product.manufacturer && <Badge variant="neutral">{product.manufacturer}</Badge>}
          {product.isWeighted && <Badge variant="blue">שקיל</Badge>}
          {product.isPrivateLabel && <Badge variant="neutral">מותג פרטי</Badge>}
        </div>
      </div>

      {/* City filter */}
      <div className="mb-3">
        <label className="text-xs font-bold text-sw-muted uppercase tracking-widest">סינון לפי עיר</label>
        <select
          value={cityFilter}
          onChange={(e) => onCityChange(e.target.value)}
          className="w-full mt-1 bg-sw-surface-2 border border-sw-border text-sw-text rounded-xl px-3 py-2.5 text-sm appearance-none"
          dir="rtl"
        >
          <option value="">כל הערים</option>
          {cities.map((c) => <option key={c} value={c}>{c}</option>)}
        </select>
      </div>

      {storeCount === 0 ? (
        <Card className="mb-3"><p className="text-sw-text text-sm">
          אין מחירים זמינים למוצר זה{cityFilter ? ` בעיר ${cityFilter}` : ''}.
        </p></Card>
      ) : (
        <>
          {/* Price summary: cheapest / average / most expensive / gap */}
          <Card glow className="mb-3">
            <p className="text-xs font-bold text-sw-muted uppercase tracking-widest mb-3">
              השוואת מחירים · {storeCount} סניפים{cityFilter ? ` · ${cityFilter}` : ''}
            </p>
            <div className="grid grid-cols-3 gap-2 mb-3">
              <Stat label="הזול ביותר" value={`₪${minPrice!.toFixed(2)}`} accent />
              <Stat label="ממוצע" value={`₪${avgPrice!.toFixed(2)}`} />
              <Stat label="היקר ביותר" value={`₪${maxPrice!.toFixed(2)}`} />
            </div>
            {spread > 0 && (
              <p className="text-xs text-sw-green text-center">
                פער בין היקר לזול: ₪{spread.toFixed(2)}{gapPct ? ` (${gapPct.toFixed(0)}%)` : ''} — כדאי להשוות!
              </p>
            )}
          </Card>

          {/* Cheapest store highlight */}
          {cheapest && (
            <Card className="mb-3">
              <p className="text-xs font-bold text-sw-muted mb-1">🏆 המחיר הזול ביותר</p>
              <div className="flex items-center justify-between">
                <div className="min-w-0">
                  <p className="font-bold text-sw-text truncate">{cheapest.chainName} · {cheapest.branchName}</p>
                  <p className="text-xs text-sw-muted">{cheapest.city}</p>
                </div>
                <span className="text-sw-green font-black text-lg font-mono-sw flex-shrink-0">₪{cheapest.price.toFixed(2)}</span>
              </div>
            </Card>
          )}

          {/* By chain */}
          {byChain.length > 1 && (
            <Card className="mb-3">
              <p className="text-xs font-bold text-sw-muted mb-2">לפי רשת</p>
              {byChain.map((c) => (
                <div key={c.chainName} className="flex items-center justify-between py-1.5 text-sm border-b border-sw-border/50 last:border-0">
                  <span className="text-sw-text">{c.chainName} <span className="text-sw-muted text-xs">({c.storeCount})</span></span>
                  <span className="font-mono-sw text-sw-text">₪{c.minPrice.toFixed(2)}{c.maxPrice > c.minPrice ? `–${c.maxPrice.toFixed(2)}` : ''}</span>
                </div>
              ))}
            </Card>
          )}

          {/* Store price table — CHP-style: chain · branch · address · promo · price · updated */}
          <Card className="mb-3">
            <p className="text-xs font-bold text-sw-muted mb-2">טבלת מחירים לפי סניף ({stores.length} מתוך {storeCount})</p>
            <div className="flex items-center justify-between text-[10px] text-sw-muted uppercase tracking-widest pb-1.5 border-b border-sw-border">
              <span>סניף וכתובת</span><span>מחיר</span>
            </div>
            {stores.map((s, i) => (
              <div key={s.storeId} className={`flex items-start justify-between py-2 text-sm border-b border-sw-border/50 last:border-0 ${i === 0 ? 'bg-sw-green/5 -mx-1 px-1 rounded-lg' : ''}`}>
                <div className="min-w-0 pl-2">
                  <p className="text-sw-text truncate">
                    {i === 0 && <span className="text-sw-green">🏆 </span>}
                    <span className="font-semibold">{s.chainName}</span> · {s.branchName}
                  </p>
                  <p className="text-[10px] text-sw-muted truncate">
                    {[s.address, s.city].filter(Boolean).join(', ')}
                  </p>
                  {s.promoDescription && (
                    <p className="text-[10px] text-sw-green truncate">🏷 {s.promoDescription}</p>
                  )}
                </div>
                <div className="text-left flex-shrink-0">
                  <span className={`font-mono-sw ${i === 0 ? 'text-sw-green font-bold' : 'text-sw-text'}`}>₪{s.price.toFixed(2)}</span>
                  {fmtDate(s.priceUpdateDate) && (
                    <p className="text-[10px] text-sw-muted">עודכן {fmtDate(s.priceUpdateDate)}</p>
                  )}
                </div>
              </div>
            ))}
          </Card>

          {/* Compare full basket CTA */}
          <Button fullWidth variant="secondary" onClick={() => router.push('/predict')} className="mb-3">
            🛒 השווה סל קניות מלא בין הסניפים
          </Button>
        </>
      )}

      {/* Add to list with quantity */}
      <Card className="mb-3 sticky bottom-20">
        <div className="flex items-center justify-between gap-3">
          <div className="flex items-center gap-1.5">
            <button onClick={dec} className="w-9 h-9 rounded-lg border border-sw-border text-sw-text hover:border-sw-green hover:text-sw-green text-lg leading-none">−</button>
            <span className="min-w-[3rem] text-center text-sm font-mono-sw text-sw-text">{qty}{product.isWeighted ? ' ק״ג' : ''}</span>
            <button onClick={inc} className="w-9 h-9 rounded-lg border border-sw-border text-sw-text hover:border-sw-green hover:text-sw-green text-lg leading-none">+</button>
          </div>
          <Button loading={adding} onClick={handleAddToList} className="flex-1">
            + הוסף לרשימה
          </Button>
        </div>
      </Card>
    </AppShell>
  );
}

function Stat({ label, value, accent }: { label: string; value: string; accent?: boolean }) {
  return (
    <div className="bg-sw-surface-2 rounded-xl p-2.5 text-center">
      <p className="text-sw-muted text-[10px] mb-0.5">{label}</p>
      <p className={`font-black text-sm font-mono-sw ${accent ? 'text-sw-green' : 'text-sw-text'}`}>{value}</p>
    </div>
  );
}
