'use client';
import { useState, useRef, useEffect, useCallback } from 'react';
import { useRouter } from 'next/navigation';
import { productsApi } from '../lib/api';
import type { ProductSearchResult } from '../types/api';

interface Props {
  onSelect?: (product: ProductSearchResult) => void;
  placeholder?: string;
  autoFocus?: boolean;
}

export function SearchAutocomplete({ onSelect, placeholder = 'חפש מוצר...', autoFocus }: Props) {
  const router = useRouter();
  const [q, setQ] = useState('');
  const [results, setResults] = useState<ProductSearchResult[]>([]);
  const [open, setOpen] = useState(false);
  const [active, setActive] = useState(-1);
  const [loading, setLoading] = useState(false);
  const containerRef = useRef<HTMLDivElement>(null);
  const timerRef = useRef<ReturnType<typeof setTimeout> | null>(null);

  // Debounced fetch
  const fetchSuggestions = useCallback((value: string) => {
    if (timerRef.current) clearTimeout(timerRef.current);
    if (value.trim().length === 0) { setResults([]); setOpen(false); return; }

    timerRef.current = setTimeout(async () => {
      setLoading(true);
      try {
        const data = await productsApi.suggest(value.trim(), 10);
        setResults(data);
        setOpen(data.length > 0);
        setActive(-1);
      } catch {
        setResults([]);
      } finally {
        setLoading(false);
      }
    }, 280);
  }, []);

  useEffect(() => {
    fetchSuggestions(q);
    return () => { if (timerRef.current) clearTimeout(timerRef.current); };
  }, [q, fetchSuggestions]);

  // Close on outside click
  useEffect(() => {
    function handleClick(e: MouseEvent) {
      if (containerRef.current && !containerRef.current.contains(e.target as Node))
        setOpen(false);
    }
    document.addEventListener('mousedown', handleClick);
    return () => document.removeEventListener('mousedown', handleClick);
  }, []);

  function handleKeyDown(e: React.KeyboardEvent) {
    if (!open || results.length === 0) return;
    if (e.key === 'ArrowDown') { e.preventDefault(); setActive((a) => Math.min(a + 1, results.length - 1)); }
    else if (e.key === 'ArrowUp') { e.preventDefault(); setActive((a) => Math.max(a - 1, -1)); }
    else if (e.key === 'Enter') {
      e.preventDefault();
      const chosen = active >= 0 ? results[active] : results[0];
      if (chosen) handleSelect(chosen);
    } else if (e.key === 'Escape') {
      setOpen(false);
      setActive(-1);
    }
  }

  function handleSelect(product: ProductSearchResult) {
    setOpen(false);
    setQ('');
    if (onSelect) {
      onSelect(product);
    } else {
      router.push(`/product/${product.productId}`);
    }
  }

  return (
    <div ref={containerRef} className="relative w-full" dir="rtl">
      <div className="relative">
        <span className="absolute right-3 top-1/2 -translate-y-1/2 text-sw-muted text-sm pointer-events-none">
          {loading ? <SpinnerInline /> : '🔍'}
        </span>
        <input
          type="text"
          dir="rtl"
          autoFocus={autoFocus}
          value={q}
          placeholder={placeholder}
          onChange={(e) => setQ(e.target.value)}
          onKeyDown={handleKeyDown}
          onFocus={() => { if (results.length > 0) setOpen(true); }}
          className="w-full bg-sw-surface border border-sw-border rounded-xl px-4 py-3 pr-10
                     text-sw-text placeholder:text-sw-muted text-sm
                     focus:outline-none focus:border-sw-green transition-colors"
        />
      </div>

      {open && results.length > 0 && (
        <ul
          role="listbox"
          className="absolute z-50 w-full mt-1 bg-sw-surface border border-sw-border
                     rounded-xl shadow-lg overflow-hidden max-h-80 overflow-y-auto"
        >
          {results.map((r, i) => (
            <li
              key={r.productId}
              role="option"
              aria-selected={i === active}
              onMouseDown={() => handleSelect(r)}
              onMouseEnter={() => setActive(i)}
              className={`flex items-center justify-between gap-2 px-4 py-3 cursor-pointer
                          transition-colors text-sm
                          ${i === active ? 'bg-sw-green/10 text-sw-text' : 'text-sw-text hover:bg-sw-surface-2'}`}
            >
              <span className="flex-1 truncate font-medium">{r.productName}</span>
              <span className="flex items-center gap-2 shrink-0 text-xs text-sw-muted">
                {r.minPrice != null && (
                  <span className="text-sw-green font-mono-sw font-semibold">
                    מ-₪{r.minPrice.toFixed(2)}
                  </span>
                )}
                {r.storeCount != null && r.storeCount > 0 && (
                  <span>{r.storeCount} סניפים</span>
                )}
              </span>
            </li>
          ))}
        </ul>
      )}
    </div>
  );
}

function SpinnerInline() {
  return (
    <span className="inline-block w-4 h-4 border-2 border-sw-border border-t-sw-green rounded-full animate-spin" />
  );
}
