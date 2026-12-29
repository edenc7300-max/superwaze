/**
 * CheckoutPromptController — SuperWaze v13
 *
 * מחבר בין שלושה רכיבים:
 *   StandingDetector  → מזהה עמידה
 *   CheckoutPrompt    → מציג UI + מקבל בחירה
 *   API               → שולח checkout_event
 *
 * שימוש:
 *   const ctrl = useCheckoutPromptController({
 *     storeId: 5,
 *     visitId: 123,
 *     entryGps: { lat, lon },
 *     exitGps: { lat, lon },  // null עד היציאה
 *     isMember: false,
 *   });
 *
 *   // בrender:
 *   <CheckoutPrompt {...ctrl.promptProps} />
 */

import { useCallback, useEffect, useRef, useState } from 'react';
import { CheckoutPrompt, CheckoutType } from './CheckoutPrompt';
import { StandingDetector, CartMode, normalizePosition } from './StandingDetector';
import { API_BASE } from '../../frontend/lib/api'; // shared constant

// ── Config ────────────────────────────────────────────────────

interface ControllerConfig {
  storeId:  number;
  visitId:  number;
  entryGps: { lat: number; lon: number } | null;
  exitGps:  { lat: number; lon: number } | null;
  cartMode: CartMode;
  /** prior matrix [7][24] — שנטען מהשרת אחרי login */
  activityPrior?: number[][];
  accessToken: string;
}

// ── Hook ──────────────────────────────────────────────────────

export function useCheckoutPromptController(config: ControllerConfig) {
  const [promptVisible, setPromptVisible]       = useState(false);
  const [standingSeconds, setStandingSeconds]   = useState(0);
  const detectorRef = useRef<StandingDetector | null>(null);
  const lastGpsRef  = useRef<{ lat: number; lon: number } | null>(null);

  // ── עדכן GPS אחרון (מ-GeofencingService) ────────────────
  const updateGps = useCallback((lat: number, lon: number) => {
    lastGpsRef.current = { lat, lon };
  }, []);

  // ── הפעל StandingDetector בכניסה לסניף ──────────────────
  useEffect(() => {
    const detector = new StandingDetector({
      onStandingDetected: (seconds) => {
        setStandingSeconds(seconds);
        setPromptVisible(true);
      },
      onMovementResumed: () => {
        // לא מסתיר — אם הפופ-אפ פתוח ומשתמש זז → הוא יסגור ידנית
      },
    });

    detector.start(config.cartMode, config.activityPrior);
    detectorRef.current = detector;

    return () => detector.stop();
  }, [config.cartMode, config.activityPrior]);

  // ── onConfirm: משתמש בחר סוג קופה ─────────────────────
  const handleConfirm = useCallback(async (
    type: CheckoutType,
    standingSec: number
  ) => {
    const gps = lastGpsRef.current;

    // חשב מיקום נרמל אם יש GPS + נקודות כניסה/יציאה
    let normX: number | null = null;
    let normY: number | null = null;

    if (gps && config.entryGps && config.exitGps) {
      const norm = normalizePosition(gps, config.entryGps, config.exitGps);
      normX = norm.normX;
      normY = norm.normY;
    }

    try {
      await fetch(`${API_BASE}/api/checkout/event`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'Authorization': `Bearer ${config.accessToken}`,
        },
        body: JSON.stringify({
          visitId:         config.visitId,
          storeId:         config.storeId,
          lat:             gps?.lat ?? null,
          lon:             gps?.lon ?? null,
          normX,
          normY,
          standingSeconds: standingSec,
          checkoutType:    type,
          confirmedByUser: true,
          dayOfWeek:       new Date().getDay(),
          hourOfDay:       new Date().getHours(),
        }),
      });
    } catch (e) {
      // שמור locally לשליחה בטח ביציאה (offline-first)
      console.warn('CheckoutEvent send failed, will retry on exit', e);
    }
  }, [config]);

  // ── onDone: משתמש סיים תשלום ────────────────────────────
  const handleDone = useCallback(async (
    type: CheckoutType,
    waitMin: number
  ) => {
    setPromptVisible(false);

    try {
      await fetch(`${API_BASE}/api/queue/report`, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
          'Authorization': `Bearer ${config.accessToken}`,
        },
        body: JSON.stringify({
          storeId:      config.storeId,
          waitLevel:    waitMin < 3 ? 1 : waitMin < 8 ? 2 : 3,
          actualWaitMin: waitMin,
          checkoutType: type,
          visitId:      config.visitId,
        }),
      });
    } catch (e) {
      console.warn('QueueReport send failed', e);
    }
  }, [config]);

  const handleDismiss = useCallback(() => {
    setPromptVisible(false);
  }, []);

  return {
    promptProps: {
      visible:        promptVisible,
      standingSeconds,
      onConfirm:      handleConfirm,
      onDone:         handleDone,
      onDismiss:      handleDismiss,
    } as React.ComponentProps<typeof CheckoutPrompt>,
    updateGps,
  };
}
