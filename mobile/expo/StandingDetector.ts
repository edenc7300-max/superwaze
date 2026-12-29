/**
 * StandingDetector — SuperWaze v12
 *
 * מזהה עמידה ממושכת (= קופה פוטנציאלית) ע"י Accelerometer בלבד.
 * לא מסתמך על GPS — עובד בתוך מבנה.
 *
 * אלגוריתם:
 *   1. דוגם Accelerometer כל 500ms
 *   2. מחשב magnitude של תאוצה: √(x²+y²+z²)
 *   3. אם |magnitude - GRAVITY| < MOTION_THRESHOLD → המכשיר סטטי
 *   4. אם סטטי ברציפות > standingThresholdMs → callback onStandingDetected
 *
 * מצב עגלה:
 *   כשהטלפון בעגלה, לא מתרחשות תנודות "צעד" אבל יש רעש מהתנועה.
 *   CART_MOTION_THRESHOLD גבוה יותר כדי לסנן רעש עגלה.
 */

import { Accelerometer } from 'expo-sensors';

// ── קבועים ────────────────────────────────────────────────────
const GRAVITY              = 9.81;    // m/s²
const HAND_MOTION_THRESHOLD = 0.8;   // m/s² — סף לזיהוי תנועה ביד
const CART_MOTION_THRESHOLD = 1.5;   // m/s² — סף גבוה יותר לעגלה
const SAMPLE_INTERVAL_MS   = 500;    // דגימה כל 500ms

export type CartMode = 'hand' | 'cart';

export type StandingState =
  | { status: 'moving' }
  | { status: 'standing'; standingSeconds: number }
  | { status: 'checkout_suggested'; standingSeconds: number };

export type StandingDetectorCallbacks = {
  onStandingDetected:  (seconds: number) => void;  // עמידה ממושכת → הצע קופה
  onMovementResumed:   () => void;                  // חזר לתנועה → בטל הצעה
  onStateChange?:      (state: StandingState) => void;
};

// ── BayesianPrior ─────────────────────────────────────────────
// P(קופה | שעה_ביום, יום_בשבוע) — מתעדכן מ-checkout_events
// ברירת מחדל: prior שטוח = 0.15 (15% מהזמן ליד קופה)
export type ActivityPrior = number[][];  // [dayOfWeek][hourOfDay] → probability

const DEFAULT_PRIOR: ActivityPrior = Array.from({ length: 7 },
  () => Array(24).fill(0.15)
);

// ── StandingDetector class ─────────────────────────────────────
export class StandingDetector {
  private _subscription: ReturnType<typeof Accelerometer.addListener> | null = null;
  private _standingStartMs: number | null = null;
  private _lastMotionMs: number = Date.now();
  private _cartMode: CartMode = 'hand';
  private _prior: ActivityPrior = DEFAULT_PRIOR;
  private _suggestedThisStop = false;

  // סף עמידה דינמי (משתנה לפי Bayesian prior)
  private _standingThresholdMs: number = 90_000;  // ברירת מחדל: 90 שניות

  constructor(
    private readonly callbacks: StandingDetectorCallbacks
  ) {}

  // ── Public API ───────────────────────────────────────────────

  start(cartMode: CartMode = 'hand', prior?: ActivityPrior): void {
    this._cartMode = cartMode;
    if (prior) this._prior = prior;
    this._updateThreshold();

    Accelerometer.setUpdateInterval(SAMPLE_INTERVAL_MS);

    this._subscription = Accelerometer.addListener(({ x, y, z }) => {
      const magnitude = Math.sqrt(x * x + y * y + z * z) * GRAVITY;
      const deviation = Math.abs(magnitude - GRAVITY);
      const threshold = this._cartMode === 'cart'
        ? CART_MOTION_THRESHOLD
        : HAND_MOTION_THRESHOLD;

      const isMoving = deviation > threshold;
      this._onSample(isMoving);
    });
  }

  stop(): void {
    this._subscription?.remove();
    this._subscription = null;
    this._standingStartMs = null;
    this._suggestedThisStop = false;
  }

  setCartMode(mode: CartMode): void {
    this._cartMode = mode;
  }

  /**
   * מוריד את סף העמידה ל-30 שניות לחלון זמן קצוב.
   * נקרא כשמשתמש לחץ "הולך לקופה".
   * @param windowMs — כמה זמן להישאר ב-threshold נמוך (ברירת מחדל: 15 דקות)
   */
  setHeadingToCheckout(active: boolean, windowMs = 15 * 60 * 1000): void {
    if (active) {
      this._standingThresholdMs = 30_000;  // 30 שניות
      // אחרי חלון הזמן — חזור לthreshold הרגיל
      setTimeout(() => this._updateThreshold(), windowMs);
    } else {
      this._updateThreshold();  // חזור ל-Bayesian threshold
    }
  }

  // עדכן prior מנתוני שרת (נקרא אחרי sync)
  updatePrior(prior: ActivityPrior): void {
    this._prior = prior;
    this._updateThreshold();
  }

  // ── Private ──────────────────────────────────────────────────

  private _onSample(isMoving: boolean): void {
    const now = Date.now();

    if (isMoving) {
      // חזר לתנועה
      if (this._standingStartMs !== null) {
        this._standingStartMs = null;
        this._suggestedThisStop = false;
        this.callbacks.onMovementResumed();
        this.callbacks.onStateChange?.({ status: 'moving' });
      }
      this._lastMotionMs = now;
      return;
    }

    // עמידה
    if (this._standingStartMs === null) {
      this._standingStartMs = now;
    }

    const standingMs = now - this._standingStartMs;
    const standingSeconds = Math.floor(standingMs / 1000);

    this.callbacks.onStateChange?.({ status: 'standing', standingSeconds });

    // הגענו לסף — הצע קופה (פעם אחת בלבד לכל עצירה)
    if (standingMs >= this._standingThresholdMs && !this._suggestedThisStop) {
      this._suggestedThisStop = true;
      this.callbacks.onStandingDetected(standingSeconds);
      this.callbacks.onStateChange?.({
        status: 'checkout_suggested',
        standingSeconds
      });
    }
  }

  // ── Bayesian threshold adjustment ────────────────────────────
  // P(קופה) גבוה → סף נמוך (נציע מהר יותר)
  // P(קופה) נמוך → סף גבוה (נחכה יותר לפני הצעה)
  private _updateThreshold(): void {
    const now = new Date();
    const hour = now.getHours();
    const day  = now.getDay();
    const prior = this._prior[day]?.[hour] ?? 0.15;

    // prior=0.30 → threshold=60s | prior=0.15 → threshold=90s | prior=0.05 → threshold=150s
    const base = 90_000;
    const factor = 0.15 / Math.max(prior, 0.01);  // normalize around default
    this._standingThresholdMs = Math.round(
      Math.min(Math.max(base * factor, 45_000), 180_000)
    );
  }

  getCurrentThresholdSeconds(): number {
    return this._standingThresholdMs / 1000;
  }
}

// ── Normalizer — מנרמל GPS ל-0-1 ─────────────────────────────
// משתמש בנקודות כניסה + יציאה לייצר מערכת קואורדינטות יחסית

export type GpsPoint = { lat: number; lon: number };

export function normalizePosition(
  point: GpsPoint,
  entry: GpsPoint,
  exit: GpsPoint
): { normX: number; normY: number } {
  // וקטור ציר ראשי: כניסה → יציאה
  const axisX = exit.lon - entry.lon;
  const axisY = exit.lat - entry.lat;
  const axisLen = Math.sqrt(axisX * axisX + axisY * axisY) || 1;

  // וקטור מהכניסה לנקודה
  const dx = point.lon - entry.lon;
  const dy = point.lat - entry.lat;

  // הטלה על הציר הראשי
  const normX = Math.min(Math.max((dx * axisX + dy * axisY) / (axisLen * axisLen), 0), 1);

  // מרחק מהציר (ניצב)
  const normY = (-dx * axisY + dy * axisX) / (axisLen * axisLen);

  return { normX, normY };
}
