'use client';

import { useState, useEffect, useCallback } from 'react';
import { useRouter } from 'next/navigation';
import { AppShell } from '../../components/layout/AppShell';
import { Card, Badge, Skeleton } from '../../components/ui/index';
import { Button } from '../../components/ui/Button';
import { productsApi, chainsApi, storesApi, listApi } from '../../lib/api';
import { toast } from '../../state/uiStore';
import type { ProductSearchResult, ChainRegistryEntry } from '../../types/api';

export default function CatalogPage() {
  const router = useRouter();
  const [listId, setListId] = useState<number | null>(null);

  useEffect(() => {
    listApi.getLists()
      .then((lists) => {
        if (lists.length > 0) {
          setListId(lists[0]!.listId);
        } else {
          listApi.createList('הרשימה שלי').then((l) => setListId(l.listId)).catch(() => {});
        }
      })
      .catch(() => {});
  }, []);

  const [items, setItems] = useState<ProductSearchResult[]>([]);
  const [total, setTotal] = useState(0);
  const [totalPages, setTotalPages] = useState(1);
  const [page, setPage] = useState(1);
  const [loading, setLoading] = useState(false);
  const [added, setAdded] = useState<Record<number, boolean>>({});

  const [q, setQ] = useState('');
  const [draftQ, setDraftQ] = useState('');
  const [chainId, setChainId] = useState<number | undefined>();
  const [city, setCity] = useState('');
  const [hasPromo, setHasPromo] = useState(false);
  const [minPrice, setMinPrice] = useState('');
  const [maxPrice, setMaxPrice] = useState('');

  const [chains, setChains] = useState<ChainRegistryEntry[]>([]);
  const [cities, setCities] = useState<string[]>([]);

  useEffect(() => {
    chainsApi.list().then((cs) => setChains(cs.filter((c) => c.status === 'supported'))).catch(() => {});
    storesApi.cities().then((list) => setCities(list.map((c) => c.city))).catch(() => {});
  }, []);

  const fetchPage = useCallback(async (p: number) => {
    setLoading(true);
    try {
      const data = await productsApi.catalog({
        q: q || undefined,
        chainId,
        city: city || undefined,
        hasPromo,
        minPrice: minPrice ? Number(minPrice) : undefined,
        maxPrice: maxPrice ? Number(maxPrice) : undefined,
        page: p,
        pageSize: 24,
      });
      setItems(data.items);
      setTotal(data.total);
      setTotalPages(data.totalPages);
    } catch {
      setItems([]);
    } finally {
      setLoading(false);
    }
  }, [q, chainId, city, hasPromo, minPrice, maxPrice]);

  useEffect(() => { fetchPage(page); }, [page, fetchPage]);
  useEffect(() => { setPage(1); }, [q, chainId, city, hasPromo, minPrice, maxPrice]);

  function handleSearch(e: React.FormEvent) {
    e.preventDefault();
    setQ(draftQ);
  }

  async function handleAddToList(product: ProductSearchResult) {
    if (!listId) {
      toast.error('יש להתחבר כדי להוסיף מוצרים לרשימה');
      return;
    }
    try {
      await listApi.addItem(listId, product.productId, product.isWeighted ? 0.5 : 1);
      setAdded((prev) => ({ ...prev, [product.productId]: true }));
      setTimeout(() => setAdded((prev) => ({ ...prev, [product.productId]: false })), 1800);
      toast.success(`${product.productName} נוסף לרשימה`);
    } catch {
      toast.error('שגיאה בהוספת מוצר');
    }
  }

  return (
    <AppShell>
      <h1 className="text-xl font-black text-sw-text mb-4">קטלוג מוצרים</h1>

      <Card className="mb-4">
        <form onSubmit={handleSearch} className="flex gap-2 mb-3">
          <input
            type="text"
            dir="rtl"
            placeholder="חפש לפי שם מוצר..."
            value={draftQ}
            onChange={(e) => setDraftQ(e.target.value)}
            className="flex-1 bg-sw-surface-2 border border-sw-border rounded-xl px-4 py-2.5 text-sm text-sw-text placeholder:text-sw-muted focus:outline-none focus:border-sw-green transition-colors"
          />
          <Button type="submit" size="sm">חפש</Button>
        </form>

        <div className="grid grid-cols-2 gap-2 text-sm">
          <select
            dir="rtl"
            value={chainId ?? ''}
            onChange={(e) => setChainId(e.target.value ? Number(e.target.value) : undefined)}
            className="bg-sw-surface-2 border border-sw-border text-sw-text rounded-xl px-3 py-2 appearance-none"
          >
            <option value="">כל הרשתות</option>
            {chains.map((c) => (
              <option key={c.chainId} value={c.chainId}>{c.chainName}</option>
            ))}
          </select>

          <select
            dir="rtl"
            value={city}
            onChange={(e) => setCity(e.target.value)}
            className="bg-sw-surface-2 border border-sw-border text-sw-text rounded-xl px-3 py-2 appearance-none"
          >
            <option value="">כל הערים</option>
            {cities.map((c) => (
              <option key={c} value={c}>{c}</option>
            ))}
          </select>

          <input
            type="number"
            dir="rtl"
            placeholder="מחיר מינ׳ (₪)"
            value={minPrice}
            onChange={(e) => setMinPrice(e.target.value)}
            min={0}
            className="bg-sw-surface-2 border border-sw-border text-sw-text rounded-xl px-3 py-2 text-sm placeholder:text-sw-muted focus:outline-none focus:border-sw-green transition-colors"
          />
          <input
            type="number"
            dir="rtl"
            placeholder="מחיר מקס׳ (₪)"
            value={maxPrice}
            onChange={(e) => setMaxPrice(e.target.value)}
            min={0}
            className="bg-sw-surface-2 border border-sw-border text-sw-text rounded-xl px-3 py-2 text-sm placeholder:text-sw-muted focus:outline-none focus:border-sw-green transition-colors"
          />
        </div>

        <label className="flex items-center gap-2 mt-3 text-sm text-sw-muted cursor-pointer select-none">
          <input
            type="checkbox"
            checked={hasPromo}
            onChange={(e) => setHasPromo(e.target.checked)}
            className="w-4 h-4 accent-sw-green"
          />
          הצג רק מוצרים במבצע
        </label>
      </Card>

      <p className="text-xs text-sw-muted mb-3">
        {loading ? 'טוען...' : `${total.toLocaleString()} מוצרים נמצאו`}
      </p>

      {loading ? (
        <div className="grid grid-cols-2 gap-3">
          {Array.from({ length: 8 }).map((_, i) => (
            <div key={i} className="bg-sw-surface border border-sw-border rounded-2xl p-3">
              <Skeleton className="h-4 w-full mb-2" />
              <Skeleton className="h-3 w-2/3 mb-3" />
              <Skeleton className="h-8 w-full" />
            </div>
          ))}
        </div>
      ) : items.length === 0 ? (
        <Card className="text-center py-8">
          <p className="text-sw-muted text-sm">לא נמצאו מוצרים</p>
          <p className="text-xs text-sw-muted/60 mt-1">נסה לשנות את הסינון</p>
        </Card>
      ) : (
        <div className="grid grid-cols-2 gap-3">
          {items.map((product) => (
            <div
              key={product.productId}
              className="bg-sw-surface border border-sw-border rounded-2xl p-3 flex flex-col"
            >
              <button
                onClick={() => router.push(`/product/${product.productId}`)}
                className="text-right flex-1 mb-3"
              >
                <p className="text-sm font-semibold text-sw-text leading-snug line-clamp-2">
                  {product.productName}
                </p>
                {product.manufacturer && (
                  <p className="text-xs text-sw-muted mt-0.5 truncate">{product.manufacturer}</p>
                )}
                <div className="flex items-center gap-1.5 mt-2 flex-wrap">
                  {product.minPrice != null && (
                    <span className="text-sw-green font-mono-sw text-sm font-bold">
                      מ-₪{product.minPrice.toFixed(2)}
                    </span>
                  )}
                  {product.storeCount != null && product.storeCount > 0 && (
                    <span className="text-xs text-sw-muted">{product.storeCount} סניפים</span>
                  )}
                  {product.isPrivateLabel && (
                    <Badge variant="blue">מותג פרטי</Badge>
                  )}
                </div>
              </button>

              <button
                onClick={() => handleAddToList(product)}
                className={`w-full py-2 rounded-xl text-xs font-semibold transition-all ${
                  added[product.productId]
                    ? 'bg-sw-green text-white'
                    : 'bg-sw-surface-2 border border-sw-border text-sw-muted hover:text-sw-text hover:border-sw-green/50'
                }`}
              >
                {added[product.productId] ? '✓ נוסף לרשימה' : '+ הוסף לרשימה'}
              </button>
            </div>
          ))}
        </div>
      )}

      {totalPages > 1 && !loading && (
        <div className="flex items-center justify-center gap-3 mt-6">
          <Button
            size="sm"
            variant="ghost"
            disabled={page <= 1}
            onClick={() => setPage((p) => p - 1)}
          >
            הקודם
          </Button>
          <span className="text-xs text-sw-muted">
            עמוד {page} מתוך {totalPages}
          </span>
          <Button
            size="sm"
            variant="ghost"
            disabled={page >= totalPages}
            onClick={() => setPage((p) => p + 1)}
          >
            הבא
          </Button>
        </div>
      )}
    </AppShell>
  );
}
