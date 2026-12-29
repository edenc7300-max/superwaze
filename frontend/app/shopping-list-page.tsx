'use client';

// Authenticated shopping-list workspace. The public landing page lives at /.
import { useEffect, useMemo, useState, useCallback } from 'react';
import { useRouter } from 'next/navigation';
import { useAuth } from '../hooks/useAuth';
import { useListStore } from '../state/listStore';
import { AppShell } from '../components/layout/AppShell';
import { Card, Skeleton, Badge } from '../components/ui/index';
import { Button } from '../components/ui/Button';
import { toast } from '../state/uiStore';
import { listApi, productsApi } from '../lib/api';
import { useDebounce } from '../hooks/useDebounce';
import type { ShoppingListItem, ProductSearchResult } from '../types/api';

const STATUS_CYCLE: Record<ShoppingListItem['itemStatus'], ShoppingListItem['itemStatus']> = {
  pending: 'checked',
  checked: 'not_found',
  not_found: 'pending',
};

export default function ShoppingListPage() {
  useAuth();
  const router = useRouter();
  const { items, loading, loadItems, updateStatus, removeItem, updateQuantity, clearList } = useListStore();
  const [isHeading, setIsHeading] = useState(false);
  const [headingLoading, setHeadingLoading] = useState(false);

  // V20: Dynamic list ID — load first list, or create one
  const [listId, setListId] = useState<number | null>(null);
  useEffect(() => {
    listApi.getLists().then((lists) => {
      if (lists.length > 0) {
        setListId(lists[0]!.listId);
        loadItems(lists[0]!.listId);
      } else {
        listApi.createList('הרשימה שלי').then((newList) => {
          setListId(newList.listId);
          loadItems(newList.listId);
        });
      }
    }).catch(() => toast.error('שגיאה בטעינת רשימות'));
  }, [loadItems]);

  // V20: Product search
  const [searchQuery, setSearchQuery] = useState('');
  const [searchResults, setSearchResults] = useState<ProductSearchResult[]>([]);
  const [searchOpen, setSearchOpen] = useState(false);
  const [addingId, setAddingId] = useState<number | null>(null);
  const debouncedQuery = useDebounce(searchQuery, 300);

  useEffect(() => {
    if (debouncedQuery.length < 1) { setSearchResults([]); return; }
    productsApi.suggest(debouncedQuery, 10).then(setSearchResults).catch(() => {});
  }, [debouncedQuery]);

  const handleAddProduct = useCallback(async (product: ProductSearchResult) => {
    if (!listId) return;
    setAddingId(product.productId);
    try {
      await listApi.addItem(listId, product.productId, product.isWeighted ? 0.5 : 1);
      await loadItems(listId);
      toast.success(`${product.productName} נוסף לרשימה`);
      setSearchQuery('');
      setSearchResults([]);
      setSearchOpen(false);
    } catch { toast.error('שגיאה בהוספת מוצר'); }
    finally { setAddingId(null); }
  }, [listId, loadItems]);

  const grouped = useMemo(() => {
    const map = new Map<string, ShoppingListItem[]>();
    for (const item of items) {
      const cat = item.categoryName || 'כללי';
      if (!map.has(cat)) map.set(cat, []);
      map.get(cat)!.push(item);
    }
    return map;
  }, [items]);

  const summary = useMemo(() => ({
    total: items.length,
    checked: items.filter((i) => i.itemStatus === 'checked').length,
    notFound: items.filter((i) => i.itemStatus === 'not_found').length,
  }), [items]);

  // Estimated cheapest-basket total (sum of best available price × quantity)
  const basketEstimate = useMemo(() => {
    let sum = 0; let priced = 0;
    for (const it of items) {
      if (it.price != null) { sum += it.price * it.quantity; priced++; }
    }
    return { sum, priced, missing: items.length - priced };
  }, [items]);

  const pct = summary.total > 0 ? (summary.checked / summary.total) * 100 : 0;

  async function handleHeadingToCheckout() {
    setHeadingLoading(true);
    try {
      if (!listId) return;
      await listApi.headingToCheckout(listId);
      setIsHeading(true);
      toast.success('מעולה! בדרך לקופה 🏃‍♂️');
    } catch {
      toast.error('שגיאה — נסה שוב');
    } finally {
      setHeadingLoading(false);
    }
  }

  if (loading) {
    return (
      <AppShell>
        <div className="flex flex-col gap-3 mt-2">
          {[1, 2, 3, 4].map((i) => (
            <Skeleton key={i} className="h-16 w-full rounded-2xl" />
          ))}
        </div>
      </AppShell>
    );
  }

  if (items.length === 0) {
    return (
      <AppShell>
        <div className="text-center mb-5 mt-2">
          <h1 className="text-2xl font-black text-sw-text mb-1">
            השוו מחירים. חסכו זמן.
          </h1>
          <p className="text-sw-muted text-sm">
            חפשו מוצר, בנו רשימה, וגלו את הסניף המשתלם ביותר — כולל זמן נסיעה ותור.
          </p>
        </div>
        <SearchBox query={searchQuery} setQuery={(q) => { setSearchQuery(q); setSearchOpen(true); }}
          results={searchResults} open={searchOpen} setOpen={setSearchOpen}
          addingId={addingId} onAdd={handleAddProduct}
          onOpenProduct={(pid) => router.push(`/product/${pid}`)} />

        {/* Popular searches */}
        <div className="mt-2">
          <p className="text-xs text-sw-muted mb-2">חיפושים נפוצים</p>
          <div className="flex flex-wrap gap-2">
            {['חלב', 'לחם', 'ביצים', 'גבינה', 'קפה', 'שמן', 'אורז', 'סוכר', 'שוקולד'].map((term) => (
              <button
                key={term}
                onClick={() => { setSearchQuery(term); setSearchOpen(true); }}
                className="px-3 py-1.5 rounded-full border border-sw-border text-sm text-sw-text hover:border-sw-green hover:text-sw-green transition-colors"
              >
                {term}
              </button>
            ))}
          </div>
        </div>

        <div className="flex flex-col items-center justify-center mt-10 gap-2 text-center opacity-70">
          <div className="text-5xl">🛒</div>
          <p className="text-sw-muted text-sm">הרשימה שלך ריקה — התחילו בחיפוש למעלה</p>
        </div>
      </AppShell>
    );
  }

  return (
    <AppShell>
      {/* V20: Product Search */}
      <SearchBox query={searchQuery} setQuery={(q) => { setSearchQuery(q); setSearchOpen(true); }}
        results={searchResults} open={searchOpen} setOpen={setSearchOpen}
        addingId={addingId} onAdd={handleAddProduct}
        onOpenProduct={(pid) => router.push(`/product/${pid}`)} />

      {/* Header */}
      <div className="mb-5">
        <div className="flex items-center justify-between mb-3">
          <h1 className="text-xl font-black text-sw-text">רשימת קניות</h1>
          <div className="flex items-center gap-3">
            <span className="text-sw-muted text-sm font-mono-sw">
              {summary.checked}/{summary.total}
            </span>
            {items.length > 0 && (
              <button
                onClick={() => { if (confirm('לרוקן את כל הרשימה?')) clearList(); }}
                className="text-xs text-sw-muted hover:text-red-400 transition-colors"
              >
                רוקן רשימה
              </button>
            )}
          </div>
        </div>
        {/* Progress */}
        <div className="h-2 bg-sw-surface-2 rounded-full overflow-hidden mb-2">
          <div
            className="h-full bg-sw-green rounded-full transition-all duration-500 ease-out"
            style={{ width: `${pct}%` }}
          />
        </div>
        <div className="flex gap-2 flex-wrap mb-3">
          {summary.checked > 0 && <Badge variant="green">✓ {summary.checked} נרכשו</Badge>}
          {summary.notFound > 0 && <Badge variant="red">✕ {summary.notFound} לא נמצאו</Badge>}
          {summary.total - summary.checked - summary.notFound > 0 && (
            <Badge variant="neutral">{summary.total - summary.checked - summary.notFound} נותרו</Badge>
          )}
        </div>

        {/* Estimated basket total (cheapest available prices) */}
        {basketEstimate.priced > 0 && (
          <Card compact className="flex items-center justify-between">
            <div>
              <p className="text-xs text-sw-muted">סל משוער (מחיר הזול ביותר)</p>
              {basketEstimate.missing > 0 && (
                <p className="text-[10px] text-yellow-400">{basketEstimate.missing} מוצרים ללא מחיר</p>
              )}
            </div>
            <span className="text-sw-green font-black text-lg font-mono-sw">₪{basketEstimate.sum.toFixed(2)}</span>
          </Card>
        )}
      </div>

      {/* Items by category */}
      <div className="flex flex-col gap-4 pb-32">
        {Array.from(grouped.entries()).map(([cat, catItems]) => {
          const allDone = catItems.every((i) => i.itemStatus !== 'pending');
          return (
            <div key={cat}>
              <p className={`text-xs font-bold uppercase tracking-widest mb-2 px-1 flex items-center gap-1.5 ${
                allDone ? 'text-sw-green' : 'text-sw-muted'
              }`}>
                {allDone && '✓'} {cat}
              </p>
              <div className="flex flex-col gap-2">
                {catItems.map((item) => (
                  <ItemRow
                    key={item.itemId}
                    item={item}
                    onCycle={() => updateStatus(item.itemId, STATUS_CYCLE[item.itemStatus])}
                    onRemove={() => removeItem(item.itemId)}
                    onQuantity={(q) => updateQuantity(item.itemId, q)}
                    onOpen={() => router.push(`/product/${item.productId}`)}
                  />
                ))}
              </div>
            </div>
          );
        })}
      </div>

      {/* Sticky CTA */}
      <div className="fixed bottom-16 inset-x-0 px-4 pb-2 max-w-2xl mx-auto left-0 right-0">
        {!isHeading ? (
          <Button
            fullWidth
            size="lg"
            loading={headingLoading}
            onClick={handleHeadingToCheckout}
            className="shadow-[0_8px_32px_rgba(34,197,94,0.25)]"
          >
            🏃‍♂️ הולך לקופה
          </Button>
        ) : (
          <div className="flex items-center justify-between bg-sw-green/10 border border-sw-green/40 rounded-2xl px-5 py-3.5">
            <div className="flex items-center gap-2">
              <div className="w-2 h-2 rounded-full bg-sw-green animate-pulse" />
              <span className="text-sw-green font-semibold text-sm">בדרך לקופה</span>
            </div>
            <button
              onClick={() => setIsHeading(false)}
              className="text-sw-muted text-xs hover:text-sw-text transition-colors"
            >
              ביטול
            </button>
          </div>
        )}
      </div>
    </AppShell>
  );
}

// ── ItemRow component ─────────────────────────────────────────
function ItemRow({
  item, onCycle, onRemove, onQuantity, onOpen,
}: {
  item: ShoppingListItem;
  onCycle: () => void;
  onRemove: () => void;
  onQuantity: (q: number) => void;
  onOpen: () => void;
}) {
  const statusColor = {
    pending: 'border-sw-border bg-transparent',
    checked: 'border-sw-green bg-sw-green',
    not_found: 'border-red-500 bg-red-500/10',
  }[item.itemStatus];

  const textStyle = {
    pending: 'text-sw-text',
    checked: 'text-sw-muted line-through',
    not_found: 'text-red-400 line-through',
  }[item.itemStatus];

  const step = item.isWeighted ? 0.5 : 1;
  const minQty = step;
  const dec = () => { const q = Math.max(minQty, +(item.quantity - step).toFixed(2)); if (q !== item.quantity) onQuantity(q); };
  const inc = () => onQuantity(+(item.quantity + step).toFixed(2));
  const lineTotal = item.price != null ? item.price * item.quantity : null;

  return (
    <Card
      compact
      className={`transition-all duration-200 ${item.itemStatus !== 'pending' ? 'opacity-60' : ''}`}
    >
      <div className="flex items-center gap-3">
        <button
          onClick={onCycle}
          className={`w-7 h-7 rounded-full border-2 flex-shrink-0 flex items-center
            justify-center transition-all duration-200 font-bold text-xs ${statusColor}`}
          aria-label="שנה סטטוס"
        >
          {item.itemStatus === 'checked' && <span className="text-sw-navy">✓</span>}
          {item.itemStatus === 'not_found' && <span className="text-red-400">✕</span>}
        </button>

        <button onClick={onOpen} className="flex-1 min-w-0 text-right">
          <p className={`font-semibold text-sm truncate ${textStyle}`}>
            {item.productName}
          </p>
          <p className="text-xs text-sw-muted mt-0.5">
            {item.price != null ? (
              <>
                <span className="text-sw-green font-mono-sw">₪{item.price.toFixed(2)}</span>
                <span className="mx-1">·</span>
                <span>סה״כ ₪{lineTotal!.toFixed(2)}</span>
              </>
            ) : (
              <span className="text-yellow-400">אין מחיר זמין</span>
            )}
          </p>
        </button>

        {/* Quantity stepper */}
        <div className="flex items-center gap-1.5 flex-shrink-0" onClick={(e) => e.stopPropagation()}>
          <button
            onClick={dec}
            className="w-7 h-7 rounded-lg border border-sw-border text-sw-text hover:border-sw-green hover:text-sw-green transition-colors text-base leading-none"
            aria-label="הפחת כמות"
          >−</button>
          <span className="min-w-[2.5rem] text-center text-sm font-mono-sw text-sw-text">
            {item.quantity}{item.isWeighted ? ' ק״ג' : ''}
          </span>
          <button
            onClick={inc}
            className="w-7 h-7 rounded-lg border border-sw-border text-sw-text hover:border-sw-green hover:text-sw-green transition-colors text-base leading-none"
            aria-label="הוסף כמות"
          >+</button>
        </div>

        <button
          onClick={onRemove}
          className="text-sw-muted hover:text-red-400 transition-colors text-sm p-1 flex-shrink-0"
          aria-label="מחק"
        >
          ✕
        </button>
      </div>
    </Card>
  );
}

// V20: Product search component
function SearchBox({
  query, setQuery, results, open, setOpen, addingId, onAdd, onOpenProduct,
}: {
  query: string;
  setQuery: (q: string) => void;
  results: ProductSearchResult[];
  open: boolean;
  setOpen: (o: boolean) => void;
  addingId: number | null;
  onAdd: (p: ProductSearchResult) => void;
  onOpenProduct: (productId: number) => void;
}) {
  return (
    <div className="relative mb-4">
      <div className="relative">
        <input
          type="text"
          value={query}
          onChange={(e) => setQuery(e.target.value)}
          onFocus={() => setOpen(true)}
          placeholder="🔍 חפש מוצר להוספה..."
          className="w-full bg-sw-surface-2 border border-sw-border text-sw-text rounded-2xl px-4 py-3 text-sm focus:outline-none focus:ring-2 focus:ring-sw-green/40 placeholder:text-sw-muted"
        />
        {query && (
          <button
            onClick={() => { setQuery(''); setOpen(false); }}
            className="absolute left-3 top-1/2 -translate-y-1/2 text-sw-muted hover:text-sw-text"
          >✕</button>
        )}
      </div>

      {open && results.length > 0 && (
        <div className="absolute z-50 w-full mt-1 bg-sw-surface border border-sw-border rounded-2xl shadow-xl max-h-64 overflow-y-auto">
          {results.map((p) => (
            <div
              key={p.productId}
              className="px-4 py-3 hover:bg-sw-surface-2 flex items-center gap-3 border-b border-sw-border/30 last:border-0 transition-colors"
            >
              <button onClick={() => onOpenProduct(p.productId)} className="flex-1 min-w-0 text-right">
                <p className="text-sm font-semibold text-sw-text truncate">{p.productName}</p>
                <p className="text-xs text-sw-muted flex items-center gap-1.5 flex-wrap">
                  {p.minPrice != null && (
                    <span className="text-sw-green font-mono-sw font-semibold">מ-₪{p.minPrice.toFixed(2)}</span>
                  )}
                  {p.storeCount ? <span>· {p.storeCount} סניפים</span> : null}
                  {p.manufacturer ? <span>· {p.manufacturer}</span> : null}
                  {p.isWeighted ? <span>· שקיל</span> : null}
                </p>
              </button>
              <button
                onClick={() => onAdd(p)}
                disabled={addingId === p.productId}
                aria-label="הוסף לרשימה"
                className="w-8 h-8 rounded-lg border border-sw-green/40 text-sw-green text-lg flex-shrink-0 flex items-center justify-center hover:bg-sw-green/10 transition-colors"
              >
                {addingId === p.productId ? '…' : '+'}
              </button>
            </div>
          ))}
        </div>
      )}

      {open && query.length >= 2 && results.length === 0 && (
        <div className="absolute z-50 w-full mt-1 bg-sw-surface border border-sw-border rounded-2xl p-4 text-center text-sw-muted text-sm">
          לא נמצאו מוצרים
        </div>
      )}
    </div>
  );
}
