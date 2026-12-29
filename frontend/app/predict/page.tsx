'use client';

import { useState, useCallback, useEffect } from 'react';
import { useRouter } from 'next/navigation';
import { useAuth } from '../../hooks/useAuth';
import { useSignalR } from '../../hooks/useSignalR';
import { AppShell } from '../../components/layout/AppShell';
import { Card, Badge, SkeletonCard } from '../../components/ui/index';
import { Button } from '../../components/ui/Button';
import { queueApi, predictApi, listApi, profileApi, storesApi } from '../../lib/api';
import { toast } from '../../state/uiStore';
import { analytics } from '../../lib/analytics';
import type { StoreCard, LaneQueueEstimate, PredictResponse } from '../../types/api';

function useFirstListId(): number {
  const [id, setId] = useState(1);

  useEffect(() => {
    listApi.getLists()
      .then((lists) => { if (lists.length > 0) setId(lists[0]!.listId); })
      .catch(() => {});
  }, []);

  return id;
}

const SCENARIOS = [
  { value: 0, label: 'עכשיו' },
  { value: 30, label: 'עוד 30 דק׳' },
  { value: 60, label: 'עוד שעה' },
];

const SORT_MODES = [
  { value: 0, label: 'הכי משתלם' },
  { value: 1, label: 'הכי זול' },
  { value: 2, label: 'הכי מהיר' },
];

export default function PredictPage() {
  useAuth();
  const listId = useFirstListId();
  const router = useRouter();
  const [result, setResult] = useState<PredictResponse | null>(null);
  const [loading, setLoading] = useState(false);
  const [scenario, setScenario] = useState(0);
  const [sortMode, setSortMode] = useState(0);
  const [city, setCity] = useState('');
  const [cities, setCities] = useState<string[]>([]);
  const [applyClubs, setApplyClubs] = useState(false);
  const [queueUpdates, setQueueUpdates] = useState<Record<number, number>>({});
  const [errorMessage, setErrorMessage] = useState('');
  const [geolocating, setGeolocating] = useState(false);

  const locateMe = useCallback(() => {
    if (typeof navigator === 'undefined' || !navigator.geolocation) {
      toast.error('הדפדפן לא תומך באיתור מיקום - בחרו עיר ידנית');
      return;
    }

    setGeolocating(true);
    navigator.geolocation.getCurrentPosition(
      async (pos) => {
        try {
          const r = await storesApi.nearestCity(pos.coords.latitude, pos.coords.longitude);
          if (r.city) {
            setCity(r.city);
            toast.success(`מיקום זוהה - מציג סניפים ב${r.city}`);
          } else {
            toast.error('לא נמצאה עיר קרובה - בחרו עיר ידנית');
          }
        } catch {
          toast.error('שגיאה בזיהוי העיר');
        } finally {
          setGeolocating(false);
        }
      },
      () => {
        setGeolocating(false);
        toast.error('לא ניתן לאתר מיקום - בחרו עיר ידנית');
      },
      { enableHighAccuracy: false, timeout: 8000, maximumAge: 600000 }
    );
  }, []);

  useEffect(() => {
    profileApi.get().then((p) => { if (p.preferredCity) setCity(p.preferredCity); }).catch(() => {});
    storesApi.cities().then((list) => setCities(list.map((c) => c.city))).catch(() => {});
    locateMe();
  }, [locateMe]);

  const storeIds = result?.stores.map((s) => s.storeId) ?? [];

  useSignalR(storeIds, useCallback((payload) => {
    setQueueUpdates((prev) => ({ ...prev, [payload.storeId]: payload.meanMinutes }));
    toast.info(`עדכון תור - ${payload.meanMinutes.toFixed(0)} דק׳`);
  }, []));

  async function handlePredict() {
    if (!city) {
      setErrorMessage('בחרו עיר או לחצו "אתר אותי" כדי להשוות סניפים קרובים ולא את כל הארץ.');
      toast.error('בחרו עיר תחילה');
      return;
    }

    setLoading(true);
    setErrorMessage('');
    analytics.track({ name: 'predict_clicked', listId, scenario });

    try {
      const data = await predictApi.predict(listId, scenario, sortMode, city || undefined, applyClubs);
      setResult(data);
    } catch (e) {
      const msg = e instanceof Error ? e.message : '';
      if (msg.includes('empty') || msg.includes('ריק')) {
        setErrorMessage('הרשימה ריקה - הוסיפו מוצרים לפני חישוב ההמלצה.');
        toast.error('הרשימה ריקה - הוסיפו מוצרים לפני ההשוואה');
      } else {
        setErrorMessage('לא הצלחנו לחשב המלצה כרגע. נסו שוב בעוד רגע.');
        toast.error('שגיאה בחישוב - נסו שוב');
      }
    } finally {
      setLoading(false);
    }
  }

  async function handleReport(storeId: number, waitLevel: number) {
    try {
      await queueApi.report(storeId, waitLevel);
      analytics.track({ name: 'queue_reported', storeId, waitLevel });
      toast.success('תודה! הדיווח התקבל');
    } catch {
      toast.error('שגיאה בשליחת הדיווח');
    }
  }

  return (
    <AppShell wide>
      <div className="max-w-2xl mx-auto">
        <h1 className="text-xl font-black text-sw-text mb-1">השוואת סל קניות</h1>
        <p className="text-sm text-sw-muted mb-4">
          לא רק המחיר הזול - אנחנו משקללים גם נסיעה, זמן קנייה ותור, ומראים איפה הכי משתלם לכם בפועל.
        </p>

        <Card className="mb-4">
          <p className="text-xs font-bold text-sw-muted uppercase tracking-widest mb-2">עיר</p>
          <select
            value={city}
            onChange={(e) => setCity(e.target.value)}
            className="w-full bg-sw-surface-2 border border-sw-border text-sw-text rounded-xl px-3 py-2.5 text-sm mb-4 appearance-none"
            dir="rtl"
          >
            <option value="">כל הסניפים (ללא סינון עיר)</option>
            {cities.map((cityOpt) => (
              <option key={cityOpt} value={cityOpt}>{cityOpt}</option>
            ))}
          </select>

          <button
            type="button"
            onClick={locateMe}
            disabled={geolocating}
            className="w-full mb-4 -mt-2 bg-sw-surface-2 border border-sw-border text-sw-text rounded-xl px-3 py-2 text-sm hover:opacity-80 disabled:opacity-50"
          >
            {geolocating ? 'מאתר מיקום...' : 'אתר אותי (GPS)'}
          </button>

          <p className="text-xs font-bold text-sw-muted uppercase tracking-widest mb-2">מתי אתם מתכננים לצאת?</p>
          <div className="flex gap-2 mb-4">
            {SCENARIOS.map((s) => (
              <button
                key={s.value}
                onClick={() => setScenario(s.value)}
                className={`flex-1 py-2 text-sm font-semibold rounded-xl border transition-all ${
                  scenario === s.value
                    ? 'bg-sw-green/10 border-sw-green text-sw-green'
                    : 'border-sw-border text-sw-muted hover:text-sw-text'
                }`}
              >
                {s.label}
              </button>
            ))}
          </div>

          <p className="text-xs font-bold text-sw-muted uppercase tracking-widest mb-2">מיון לפי</p>
          <div className="flex gap-2 mb-4">
            {SORT_MODES.map((s) => (
              <button
                key={s.value}
                onClick={() => setSortMode(s.value)}
                className={`flex-1 py-1.5 text-xs font-semibold rounded-xl border transition-all ${
                  sortMode === s.value
                    ? 'bg-sw-green/10 border-sw-green text-sw-green'
                    : 'border-sw-border text-sw-muted hover:text-sw-text'
                }`}
              >
                {s.label}
              </button>
            ))}
          </div>

          <label className="flex items-center gap-2 mb-4 text-sm text-sw-muted cursor-pointer select-none">
            <input
              type="checkbox"
              checked={applyClubs}
              onChange={(e) => setApplyClubs(e.target.checked)}
              className="w-4 h-4 accent-sw-green"
            />
            <span>
              החל הנחות מועדון
              <span className="text-xs text-yellow-400/80 mr-1">(לפי הגדרת המשתמש - לא מאומת)</span>
            </span>
          </label>

          <Button fullWidth onClick={handlePredict} loading={loading}>
            חשב המלצה
          </Button>
        </Card>
      </div>

      {errorMessage && !loading && (
        <div className="max-w-2xl mx-auto mb-4">
          <Card>
            <p className="text-sm font-semibold text-yellow-400">{errorMessage}</p>
          </Card>
        </div>
      )}

      {loading && (
        <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 items-start">
          {[1, 2, 3, 4].map((i) => <SkeletonCard key={i} />)}
        </div>
      )}

      {!loading && !result && (
        <div className="flex flex-col items-center justify-center min-h-[40vh] gap-3 text-center">
          <div className="text-5xl">🛒</div>
          <p className="text-sw-muted text-sm">לחצו על &quot;חשב המלצה&quot; כדי לראות את הסניפים הכי משתלמים</p>
        </div>
      )}

      {result && !loading && (
        <div className="flex flex-col gap-3">
          <p className="text-xs text-sw-muted">
            {result.stores.length} סניפים נמצאו · {city ? `עיר: ${city}` : 'כל הערים'}
          </p>

          {(() => {
            const baskets = result.stores.map((s) => s.basketCost).filter((b) => b > 0);
            if (baskets.length < 2) return null;
            const min = Math.min(...baskets), max = Math.max(...baskets);
            const save = max - min;
            if (save < 0.5) return null;
            return (
              <Card glow>
                <div className="flex items-center justify-between">
                  <div>
                    <p className="text-sm font-bold text-sw-text">חיסכון אפשרי על אותו סל</p>
                    <p className="text-xs text-sw-muted">בין הסניף הזול (₪{min.toFixed(2)}) ליקר (₪{max.toFixed(2)})</p>
                  </div>
                  <span className="text-sw-green font-black text-xl font-mono-sw">₪{save.toFixed(2)}</span>
                </div>
              </Card>
            );
          })()}

          {result.stores.length === 0 && (
            <Card>
              <p className="text-sm text-sw-text mb-1">לא נמצאו סניפים עם מחירים למוצרים שברשימה{city ? ` בעיר ${city}` : ''}.</p>
              <p className="text-xs text-sw-muted">נסו לבחור עיר אחרת, להסיר את סינון העיר, או להוסיף מוצרים אחרים לרשימה.</p>
            </Card>
          )}

          <div className="grid grid-cols-1 sm:grid-cols-2 gap-3 items-start">
            {result.stores.map((store) => (
              <StoreCardComponent
                key={store.storeId}
                store={store}
                liveQueueMins={queueUpdates[store.storeId]}
                onReport={(level) => handleReport(store.storeId, level)}
                onNavigate={() => {
                  analytics.track({ name: 'navigation_started', storeId: store.storeId });
                  router.push(`/navigation?storeId=${store.storeId}&listId=${listId}`);
                }}
                onSelect={() => analytics.track({ name: 'store_selected', storeId: store.storeId, chainName: store.chainName })}
              />
            ))}
          </div>
        </div>
      )}
    </AppShell>
  );
}

function StoreCardComponent({
  store, liveQueueMins, onReport, onNavigate, onSelect,
}: {
  store: StoreCard;
  liveQueueMins?: number;
  onReport: (level: number) => void;
  onNavigate: () => void;
  onSelect: () => void;
}) {
  const [expanded, setExpanded] = useState(false);
  const queueMins = liveQueueMins ?? store.queueMinutes;
  const savings = store.basketCostRegular - store.basketCost;
  const totalItems = store.coveredCount + store.missingCount;

  return (
    <Card glow={store.isBestNet} onClick={() => { setExpanded(!expanded); onSelect(); }} className="cursor-pointer">
      <div className="flex gap-1.5 mb-2 flex-wrap">
        {store.isBestNet && <Badge variant="green">הכי משתלם</Badge>}
        {store.isCheapest && <Badge variant="blue">הכי זול</Badge>}
        {store.isFastest && <Badge variant="yellow">הכי מהיר</Badge>}
        {store.missingCount > 0 && <Badge variant="yellow">{store.missingCount} חסרים</Badge>}
      </div>

      {store.isBestNet && (
        <p className="text-xs text-sw-green font-medium mb-3">
          מומלץ עבורך - האיזון הטוב ביותר בין מחיר הסל, מרחק וזמן.
        </p>
      )}

      <div className="mb-3">
        <h2 className="font-black text-sw-text text-base leading-snug">
          {store.chainName}
          <span className="font-medium text-slate-400"> · {store.branchName}</span>
        </h2>
        <p className="text-xs text-slate-400 mt-0.5">
          {store.city} · נמצאו {store.coveredCount} מתוך {totalItems} מוצרים
        </p>
      </div>

      <div className="bg-sw-surface-2 rounded-xl p-3 mb-2">
        <p className="text-xs text-slate-300">
          {store.missingCount > 0
            ? `סה״כ ידוע · ${store.coveredCount} מתוך ${totalItems} מוצרים`
            : 'סל קניות · לתשלום בקופה'}
        </p>
        <p className="text-sw-text font-black text-2xl font-mono-sw mt-0.5 leading-none">
          ₪{store.basketCost.toFixed(2)}
        </p>
        {store.missingCount > 0 && (
          <p className="text-[10px] text-yellow-400/80 mt-1">
            הסכום חלקי — ל-{store.missingCount} מוצרים אין מחיר בסניף זה
          </p>
        )}
        {savings > 0 && (
          <p className="text-xs text-sw-green mt-1">
            מחיר מלא ₪{store.basketCostRegular.toFixed(2)} · חסכת ₪{savings.toFixed(2)}
          </p>
        )}
      </div>

      {store.clubDiscount && (
        <div className="bg-yellow-500/5 border border-yellow-500/20 rounded-xl px-3 py-2 mb-2">
          <p className="text-xs text-yellow-400 font-semibold">
            עם {store.clubDiscount.clubName}: ₪{(store.basketCostRegular - store.clubDiscount.savings).toFixed(2)}
            <span className="mr-1 font-normal opacity-70">(חיסכון ₪{store.clubDiscount.savings.toFixed(2)})</span>
          </p>
          <p className="text-[10px] text-yellow-400/60 mt-0.5">{store.clubDiscount.note}</p>
        </div>
      )}

      <div className="grid grid-cols-3 gap-2">
        <Metric label="נסיעה" value={`${store.travelMinutesOneWay.toFixed(0)} דק׳`} />
        <Metric label="תור" value={`${queueMins.toFixed(0)} דק׳`} highlight={queueMins} />
        <Metric label="עלות משוקללת" sub="כולל זמן ונסיעה" value={`₪${store.netCost.toFixed(0)}`} />
      </div>

      {expanded && (
        <div className="mt-3 pt-3 border-t border-sw-border animate-in" onClick={(e) => e.stopPropagation()}>
          <p className="text-sm font-bold text-sw-text mb-2">פירוט הסל</p>
          <div className="rounded-xl border border-sw-border overflow-hidden mb-3">
            <div className="flex items-center bg-sw-surface-2 px-3 py-1.5 text-[10px] text-slate-400 font-semibold tracking-wide">
              <span className="flex-1">מוצר</span>
              <span className="w-[4.5rem] text-left">כמות × יח׳</span>
              <span className="w-16 text-left">סה״כ</span>
            </div>
            {store.items.map((it) => (
              <div key={it.productId} className="flex items-start px-3 py-2 border-t border-sw-border/50 text-sm">
                <div className="flex-1 min-w-0 pl-2">
                  <p className="text-sw-text truncate">{it.productName}</p>
                  <p className="text-[10px] text-slate-400 font-mono-sw">
                    {it.barcode}{it.unit && it.unit !== 'unit' ? ` · ${it.unit}` : ''}
                  </p>
                  {it.hasPromo && it.promoDescription && (
                    <p className="text-[10px] text-sw-green truncate">{it.promoDescription} (-₪{it.promoSavings.toFixed(2)})</p>
                  )}
                </div>
                <span className="w-[4.5rem] text-left text-slate-300 font-mono-sw text-xs pt-0.5">
                  {it.quantity}×₪{it.unitPrice.toFixed(2)}
                </span>
                <span className="w-16 text-left text-sw-text font-mono-sw font-semibold pt-0.5">
                  ₪{it.lineTotal.toFixed(2)}
                </span>
              </div>
            ))}
            {store.missingItems.map((m) => (
              <div key={m.productId} className="flex items-center px-3 py-2 border-t border-sw-border/50 text-sm">
                <div className="flex-1 min-w-0 pl-2">
                  <p className="text-slate-300 truncate">{m.productName}</p>
                  <p className="text-[10px] text-slate-500 font-mono-sw">{m.barcode}</p>
                </div>
                <span className="text-yellow-400 text-xs flex-shrink-0">אין מחיר בסניף</span>
              </div>
            ))}
            <div className="flex items-center px-3 py-2 border-t border-sw-border bg-sw-surface-2 text-sm font-bold">
              <span className="flex-1 text-sw-text">
                {store.missingCount > 0
                  ? `סה״כ ידוע (${store.coveredCount} מתוך ${totalItems})`
                  : `סה״כ סל (${store.coveredCount} מוצרים)`}
              </span>
              <span className="text-sw-text font-mono-sw">₪{store.basketCost.toFixed(2)}</span>
            </div>
          </div>

          <p className="text-sm font-bold text-sw-text mb-2">איך חישבנו את העלות המשוקללת</p>
          <div className="rounded-xl border border-sw-border overflow-hidden mb-3 text-sm">
            <Row label="סל קניות" value={`₪${store.basketCost.toFixed(2)}`} />
            <Row label="עלות דלק (הלוך-חזור)" value={`₪${store.fuelCost.toFixed(2)}`} />
            <Row label={`שווי זמן (${store.totalMinutesRoundTrip.toFixed(0)} דק׳ סה״כ)`} value={`₪${store.timeCost.toFixed(2)}`} />
            <div className="flex items-center px-3 py-2 border-t border-sw-border bg-sw-surface-2 font-bold">
              <span className="flex-1 text-sw-text">עלות משוקללת</span>
              <span className="text-sw-text font-mono-sw">₪{store.netCost.toFixed(2)}</span>
            </div>
          </div>

          <div className="rounded-xl border border-sw-border overflow-hidden mb-3 text-sm">
            <Row label="נסיעה (הלוך-חזור)" value={`${(store.travelMinutesOneWay * 2).toFixed(0)} דק׳`} />
            <Row label="קנייה בסניף" value={`${store.inStoreMinutes.toFixed(0)} דק׳`} />
            <Row label="תור + קופה" value={`${queueMins.toFixed(0)} דק׳`} />
            <div className="flex items-center px-3 py-2 border-t border-sw-border bg-sw-surface-2 font-bold">
              <span className="flex-1 text-sw-text">סה״כ זמן</span>
              <span className="text-sw-text font-mono-sw">{store.totalMinutesRoundTrip.toFixed(0)} דק׳</span>
            </div>
          </div>

          {store.queueByLane?.length > 0 && (
            <div className="mb-3">
              <p className="text-sm font-bold text-sw-text mb-2">תורים לפי סוג קופה</p>
              <div className="flex gap-2 flex-wrap">
                {store.queueByLane.map((lane) => (
                  <LaneChip key={lane.laneType} lane={lane} />
                ))}
              </div>
            </div>
          )}

          {store.promos.promoCount > 0 && (
            <div className="mb-3">
              <p className="text-sm font-bold text-sw-text mb-2">
                מבצעים ({store.promos.promoCount}) · חיסכון ₪{store.promos.totalSavings.toFixed(2)}
              </p>
              {store.promos.topPromos.map((p, i) => (
                <div key={i} className="flex items-center px-1 py-1.5 text-sm border-b border-sw-border/50 last:border-0">
                  <span className="text-slate-300 truncate flex-1 pl-2">{p.productName}</span>
                  <span className="text-sw-green font-semibold font-mono-sw flex-shrink-0">-₪{p.savings.toFixed(2)}</span>
                </div>
              ))}
            </div>
          )}

          <div className="mb-3">
            <p className="text-sm font-bold text-sw-text mb-2">דווחו על מצב התור עכשיו</p>
            <div className="flex gap-2">
              {[
                { level: 1, label: 'קצר', color: 'border-sw-green text-sw-green' },
                { level: 2, label: 'בינוני', color: 'border-yellow-500 text-yellow-400' },
                { level: 3, label: 'ארוך', color: 'border-red-500 text-red-400' },
              ].map(({ level, label, color }) => (
                <button
                  key={level}
                  onClick={(e) => { e.stopPropagation(); onReport(level); }}
                  className={`flex-1 py-1.5 text-xs font-semibold rounded-xl border transition-all hover:opacity-80 ${color}`}
                >
                  {label}
                </button>
              ))}
            </div>
          </div>

          <Button
            fullWidth
            variant="secondary"
            size="sm"
            onClick={(e) => { e.stopPropagation(); onNavigate(); }}
          >
            ניווט בסניף
          </Button>
        </div>
      )}

      <div className="text-center mt-3 text-xs text-slate-400 font-medium">
        {expanded ? 'פחות פרטים' : 'עוד פרטים'}
      </div>
    </Card>
  );
}

function Row({ label, value }: { label: string; value: string }) {
  return (
    <div className="flex items-center px-3 py-2 border-t border-sw-border/50 first:border-t-0">
      <span className="flex-1 text-slate-300">{label}</span>
      <span className="text-sw-text font-mono-sw">{value}</span>
    </div>
  );
}

function Metric({ label, value, sub, accent, highlight }: {
  label: string;
  value: string;
  sub?: string;
  accent?: boolean;
  highlight?: number;
}) {
  const qColor = highlight != null
    ? highlight < 5 ? 'text-sw-green' : highlight < 10 ? 'text-yellow-400' : 'text-red-400'
    : '';
  return (
    <div className="bg-sw-surface-2 rounded-xl px-2 py-2.5 text-center">
      <p className="text-slate-400 text-xs mb-0.5">{label}</p>
      <p className={`font-black text-sm font-mono-sw ${accent ? 'text-sw-green' : qColor || 'text-sw-text'}`}>
        {value}
      </p>
      {sub && <p className="text-slate-500 text-[9px] mt-0.5 leading-tight">{sub}</p>}
    </div>
  );
}

function LaneChip({ lane }: { lane: LaneQueueEstimate }) {
  const labels = { regular: 'רגילה', self: 'עצמאית', express: 'מהירה' };
  const confidence = lane.confidence === 'high' ? 'border-sw-green/30' : 'border-sw-border';
  return (
    <div className={`flex items-center gap-1.5 px-2.5 py-1.5 bg-sw-surface-2 border ${confidence} rounded-xl text-xs`}>
      <span className="text-sw-muted">{labels[lane.laneType]}</span>
      <span className="font-bold text-sw-text font-mono-sw">{lane.waitMinutes.toFixed(0)} דק׳</span>
      {lane.source === 'mmC' && lane.confidence === 'high' && (
        <span className="text-sw-green text-[10px]">●</span>
      )}
    </div>
  );
}
