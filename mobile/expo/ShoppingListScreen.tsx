/**
 * ShoppingListScreen — SuperWaze v15
 *
 * מסך הקניות בתוך הסניף. שלושה מצבים לפריט:
 *   pending   — עיגול ריק
 *   checked   — וי ירוק
 *   not_found — X אדום (שולח נתון לשרת)
 *
 * כפתור "הולך לקופה":
 *   - תמיד גלוי בתחתית
 *   - מוריד StandingDetector ל-30 שניות
 *   - Undo כ-toast ל-5 שניות
 *
 * State מקומי + sync לשרת (optimistic update).
 */

import React, {
  useCallback, useEffect, useMemo, useRef, useState,
} from 'react';
import {
  Animated,
  FlatList,
  Pressable,
  StyleSheet,
  Text,
  View,
} from 'react-native';
import { CheckoutPrompt } from './CheckoutPrompt';
import { useCheckoutPromptController } from './CheckoutPromptController';
import { API_BASE } from '../../frontend/lib/api';

// ── Types ────────────────────────────────────────────────────

export type ItemStatus = 'pending' | 'checked' | 'not_found';

export interface ShoppingItem {
  itemId:      number;
  productId:   number;
  productName: string;
  quantity:    number;
  unit:        string;
  zoneName:    string;  // מחלקה (ירקות / חלב / ...)
  price?:      number;
  status:      ItemStatus;
}

interface Props {
  listId:      number;
  storeId:     number;
  visitId:     number;
  storeName:   string;
  items:       ShoppingItem[];
  accessToken: string;
}

// ── Component ─────────────────────────────────────────────────

export function ShoppingListScreen({
  listId, storeId, visitId, storeName, items: initialItems, accessToken,
}: Props) {
  const [items, setItems]                       = useState(initialItems);
  const [isHeadingToCheckout, setIsHeading]    = useState(false);
  const [toastMessage, setToastMessage]         = useState<string | null>(null);
  const [showCheckoutPrompt, setShowPrompt]     = useState(false);
  const toastTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const headingTimer = useRef<ReturnType<typeof setTimeout> | null>(null);
  const toastAnim = useRef(new Animated.Value(0)).current;

  // ── Checkout prompt controller ───────────────────────────
  const checkoutCtrl = useCheckoutPromptController({
    storeId, visitId,
    entryGps: null, exitGps: null,
    cartMode: 'hand',
    accessToken,
  });

  // ── Summary stats ────────────────────────────────────────
  const summary = useMemo(() => ({
    total:    items.length,
    checked:  items.filter(i => i.status === 'checked').length,
    notFound: items.filter(i => i.status === 'not_found').length,
    pending:  items.filter(i => i.status === 'pending').length,
  }), [items]);

  // ── Update item status ───────────────────────────────────

  const updateStatus = useCallback(async (itemId: number, newStatus: ItemStatus) => {
    // Optimistic update
    setItems(prev => prev.map(i =>
      i.itemId === itemId ? { ...i, status: newStatus } : i));

    try {
      await fetch(`${API_BASE}/api/shopping-list/item/${itemId}/status`, {
        method: 'PATCH',
        headers: {
          'Content-Type': 'application/json',
          'Authorization': `Bearer ${accessToken}`,
        },
        body: JSON.stringify({ status: newStatus }),
      });
    } catch {
      // Rollback on failure
      setItems(prev => prev.map(i =>
        i.itemId === itemId ? { ...i, status: 'pending' } : i));
      showToast('שגיאה בשמירה — נסה שוב');
    }
  }, [accessToken]);

  // ── Cycle status on tap: pending → checked → not_found → pending
  const cycleStatus = useCallback((item: ShoppingItem) => {
    const next: Record<ItemStatus, ItemStatus> = {
      pending:   'checked',
      checked:   'not_found',
      not_found: 'pending',
    };
    updateStatus(item.itemId, next[item.status]);
  }, [updateStatus]);

  // ── "הולך לקופה" ─────────────────────────────────────────

  const handleHeadingToCheckout = useCallback(async () => {
    setIsHeading(true);

    // שלח לשרת
    try {
      await fetch(`${API_BASE}/api/shopping-list/${listId}/heading-to-checkout`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'Authorization': `Bearer ${accessToken}`,
        },
        body: JSON.stringify({ visitId }),
      });
    } catch { /* offline — ממשיך */ }

    showToast('בדרך לקופה — לחץ לביטול', 5000, handleUndoCheckout);

    // אחרי 15 דקות — חזור למצב רגיל אוטומטית
    headingTimer.current = setTimeout(() => setIsHeading(false), 15 * 60 * 1000);

    // הצג CheckoutPrompt מיד אם StandingDetector עדיין לא הפעיל
    // (המשתמש הגיע לקופה ולחץ לפני שה-Detector זיהה)
    setShowPrompt(true);
  }, [listId, visitId, accessToken]);

  const handleUndoCheckout = useCallback(async () => {
    setIsHeading(false);
    setShowPrompt(false);
    if (headingTimer.current) clearTimeout(headingTimer.current);

    try {
      await fetch(`${API_BASE}/api/shopping-list/${listId}/cancel-checkout`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'Authorization': `Bearer ${accessToken}`,
        },
        body: JSON.stringify({ visitId }),
      });
    } catch { /* offline */ }

    showToast('ממשיך לקנות');
  }, [listId, visitId, accessToken]);

  // ── Toast ────────────────────────────────────────────────

  const showToast = useCallback((
    message: string,
    duration = 3000,
    _onUndo?: () => void,
  ) => {
    setToastMessage(message);
    if (toastTimer.current) clearTimeout(toastTimer.current);

    Animated.sequence([
      Animated.timing(toastAnim, { toValue: 1, duration: 200, useNativeDriver: true }),
      Animated.delay(duration - 400),
      Animated.timing(toastAnim, { toValue: 0, duration: 200, useNativeDriver: true }),
    ]).start(() => setToastMessage(null));

    toastTimer.current = setTimeout(() => setToastMessage(null), duration);
  }, []);

  // ── Render item ──────────────────────────────────────────

  const renderItem = useCallback(({ item }: { item: ShoppingItem }) => (
    <Pressable
      onPress={() => cycleStatus(item)}
      style={({ pressed }) => [styles.itemRow, pressed && styles.itemRowPressed]}
    >
      <StatusIcon status={item.status} />
      <View style={styles.itemInfo}>
        <Text style={[
          styles.itemName,
          item.status === 'checked'   && styles.itemChecked,
          item.status === 'not_found' && styles.itemNotFound,
        ]}>
          {item.productName}
        </Text>
        <Text style={styles.itemMeta}>
          {item.quantity} {item.unit}
          {item.price ? `  ·  ₪${item.price.toFixed(2)}` : ''}
        </Text>
      </View>
      {item.status === 'not_found' && (
        <Text style={styles.notFoundBadge}>לא נמצא</Text>
      )}
    </Pressable>
  ), [cycleStatus]);

  // ── Group by zone ────────────────────────────────────────
  const sections = useMemo(() => {
    const map = new Map<string, ShoppingItem[]>();
    for (const item of items) {
      if (!map.has(item.zoneName)) map.set(item.zoneName, []);
      map.get(item.zoneName)!.push(item);
    }
    return Array.from(map.entries()).map(([zone, zoneItems]) => ({
      zone, zoneItems,
      allDone: zoneItems.every(i => i.status !== 'pending'),
    }));
  }, [items]);

  const flatData = useMemo(() =>
    sections.flatMap(s => [
      { type: 'header' as const, zone: s.zone, allDone: s.allDone },
      ...s.zoneItems.map(i => ({ type: 'item' as const, item: i })),
    ]), [sections]);

  // ── Render ────────────────────────────────────────────────

  return (
    <View style={styles.container}>

      {/* Header */}
      <View style={styles.header}>
        <Text style={styles.storeName}>{storeName}</Text>
        <ProgressBar
          checked={summary.checked}
          notFound={summary.notFound}
          total={summary.total}
        />
        <Text style={styles.progressText}>
          {summary.checked} מתוך {summary.total} נרכשו
          {summary.notFound > 0 ? `  ·  ${summary.notFound} לא נמצאו` : ''}
        </Text>
      </View>

      {/* List */}
      <FlatList
        data={flatData}
        keyExtractor={(d, i) =>
          d.type === 'header' ? `h-${d.zone}` : `i-${d.item.itemId}`}
        renderItem={({ item: d }) => {
          if (d.type === 'header') {
            return (
              <View style={[styles.zoneHeader, d.allDone && styles.zoneHeaderDone]}>
                <Text style={styles.zoneHeaderText}>{d.zone}</Text>
                {d.allDone && <Text style={styles.zoneDoneCheck}>✓</Text>}
              </View>
            );
          }
          return renderItem({ item: d.item });
        }}
        contentContainerStyle={{ paddingBottom: 120 }}
      />

      {/* Toast */}
      {toastMessage && (
        <Animated.View style={[styles.toast, { opacity: toastAnim }]}>
          <Text style={styles.toastText}>{toastMessage}</Text>
          {isHeadingToCheckout && (
            <Pressable onPress={handleUndoCheckout}>
              <Text style={styles.toastUndo}>ביטול</Text>
            </Pressable>
          )}
        </Animated.View>
      )}

      {/* Bottom action bar */}
      <View style={styles.bottomBar}>
        {!isHeadingToCheckout ? (
          <Pressable
            onPress={handleHeadingToCheckout}
            style={styles.checkoutBtn}
          >
            <Text style={styles.checkoutBtnText}>🏃‍♂️ הולך לקופה</Text>
          </Pressable>
        ) : (
          <View style={styles.headingState}>
            <Text style={styles.headingStateText}>⏱ בדרך לקופה...</Text>
            <Pressable onPress={handleUndoCheckout} style={styles.undoBtn}>
              <Text style={styles.undoBtnText}>אני עדיין קונה</Text>
            </Pressable>
          </View>
        )}
      </View>

      {/* CheckoutPrompt — מופעל מה-StandingDetector או מ-"הולך לקופה" */}
      <CheckoutPrompt
        {...checkoutCtrl.promptProps}
        visible={showCheckoutPrompt || checkoutCtrl.promptProps.visible}
      />

    </View>
  );
}

// ── Sub-components ────────────────────────────────────────────

function StatusIcon({ status }: { status: ItemStatus }) {
  return (
    <View style={[
      styles.statusIcon,
      status === 'checked'   && styles.statusIconChecked,
      status === 'not_found' && styles.statusIconNotFound,
    ]}>
      {status === 'checked'   && <Text style={styles.statusIconText}>✓</Text>}
      {status === 'not_found' && <Text style={styles.statusIconText}>✗</Text>}
    </View>
  );
}

function ProgressBar({
  checked, notFound, total,
}: { checked: number; notFound: number; total: number }) {
  const checkedPct  = total > 0 ? (checked / total) * 100 : 0;
  const notFoundPct = total > 0 ? (notFound / total) * 100 : 0;

  return (
    <View style={styles.progressBar}>
      <View style={[styles.progressChecked,  { width: `${checkedPct}%` as any }]} />
      <View style={[styles.progressNotFound, { width: `${notFoundPct}%` as any }]} />
    </View>
  );
}

// ── Styles ────────────────────────────────────────────────────

const styles = StyleSheet.create({
  container:   { flex: 1, backgroundColor: '#0a1628' },
  header:      { padding: 16, paddingTop: 20, backgroundColor: '#0f1f3d', borderBottomWidth: 1, borderColor: '#1a2d50' },
  storeName:   { color: '#e5e7eb', fontSize: 18, fontWeight: '800', marginBottom: 10 },
  progressBar: { height: 6, backgroundColor: '#1a2d50', borderRadius: 3, flexDirection: 'row', overflow: 'hidden', marginBottom: 6 },
  progressChecked:  { height: '100%', backgroundColor: '#22c55e', borderRadius: 3 },
  progressNotFound: { height: '100%', backgroundColor: '#ef4444', borderRadius: 3 },
  progressText:{ color: '#9ca3af', fontSize: 12 },

  // Zone header
  zoneHeader:    { paddingHorizontal: 16, paddingVertical: 8, flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' },
  zoneHeaderDone:{ opacity: 0.5 },
  zoneHeaderText:{ color: '#6b7280', fontSize: 12, fontWeight: '700', textTransform: 'uppercase', letterSpacing: 1 },
  zoneDoneCheck: { color: '#22c55e', fontSize: 14 },

  // Item row
  itemRow:       { flexDirection: 'row', alignItems: 'center', paddingHorizontal: 16, paddingVertical: 14, borderBottomWidth: 1, borderColor: '#0f1f3d', gap: 12 },
  itemRowPressed:{ backgroundColor: '#0f1f3d' },
  itemInfo:      { flex: 1 },
  itemName:      { color: '#e5e7eb', fontSize: 16 },
  itemChecked:   { color: '#4b5563', textDecorationLine: 'line-through' },
  itemNotFound:  { color: '#6b7280', textDecorationLine: 'line-through' },
  itemMeta:      { color: '#6b7280', fontSize: 12, marginTop: 2 },
  notFoundBadge: { color: '#ef4444', fontSize: 11, fontWeight: '600', borderWidth: 1, borderColor: '#ef4444', borderRadius: 4, paddingHorizontal: 6, paddingVertical: 2 },

  // Status icon
  statusIcon:          { width: 26, height: 26, borderRadius: 13, borderWidth: 2, borderColor: '#374151', alignItems: 'center', justifyContent: 'center' },
  statusIconChecked:   { backgroundColor: '#22c55e', borderColor: '#22c55e' },
  statusIconNotFound:  { backgroundColor: '#1a0a0a', borderColor: '#ef4444' },
  statusIconText:      { color: '#fff', fontSize: 13, fontWeight: '700' },

  // Toast
  toast:       { position: 'absolute', bottom: 90, alignSelf: 'center', backgroundColor: '#1f2937', borderRadius: 12, paddingVertical: 10, paddingHorizontal: 18, flexDirection: 'row', gap: 12, alignItems: 'center', elevation: 8 },
  toastText:   { color: '#e5e7eb', fontSize: 14 },
  toastUndo:   { color: '#22c55e', fontSize: 14, fontWeight: '700' },

  // Bottom bar
  bottomBar:      { position: 'absolute', bottom: 0, left: 0, right: 0, padding: 16, paddingBottom: 32, backgroundColor: '#0f1f3d', borderTopWidth: 1, borderColor: '#1a2d50' },
  checkoutBtn:    { backgroundColor: '#22c55e', borderRadius: 14, paddingVertical: 16, alignItems: 'center' },
  checkoutBtnText:{ color: '#000', fontSize: 17, fontWeight: '800' },
  headingState:   { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between' },
  headingStateText:{ color: '#22c55e', fontSize: 15, fontWeight: '600' },
  undoBtn:        { borderWidth: 1, borderColor: '#374151', borderRadius: 10, paddingVertical: 8, paddingHorizontal: 14 },
  undoBtnText:    { color: '#9ca3af', fontSize: 13 },
});
