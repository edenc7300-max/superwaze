/**
 * CheckoutPrompt — SuperWaze v13
 *
 * מודאל שצף כשה-StandingDetector מזהה עמידה ממושכת.
 * שלושה כפתורים בלבד — פרקשן אפס.
 *
 * Flow:
 *   StandingDetector.onStandingDetected(seconds)
 *     → CheckoutPrompt מוצג
 *     → משתמש בוחר סוג קופה / "לא בקופה"
 *     → onConfirm(type, seconds) → שולח ל-API
 *     → Timer מתחיל (מדידת זמן המתנה)
 *     → onDone(waitMin) → שולח ל-API
 *
 * UX decision: המודאל לא חוסם את המסך.
 * הוא צף בתחתית (bottom sheet) כדי שהמשתמש יוכל
 * להמשיך לראות את רשימת הקניות.
 */

import React, { useCallback, useEffect, useRef, useState } from 'react';
import {
  Animated,
  Modal,
  Pressable,
  StyleSheet,
  Text,
  View,
} from 'react-native';

// ── Types ────────────────────────────────────────────────────

export type CheckoutType = 'regular' | 'express' | 'self';

export type CheckoutPromptCallbacks = {
  /** משתמש בחר סוג קופה — שלח לשרת + התחל טיימר */
  onConfirm: (type: CheckoutType, standingSeconds: number) => void;
  /** משתמש אישר סיום תשלום — שלח זמן המתנה */
  onDone: (type: CheckoutType, waitMinutes: number) => void;
  /** משתמש לחץ "לא בקופה" — בטל */
  onDismiss: () => void;
};

type Phase = 'ask_type' | 'timing' | 'hidden';

// ── Component ─────────────────────────────────────────────────

interface Props extends CheckoutPromptCallbacks {
  /** מספר שניות שהמשתמש כבר עומד (מה-StandingDetector) */
  standingSeconds: number;
  /** האם לוחץ על "ביטול" מוחה גם את הcluster hint */
  visible: boolean;
}

export function CheckoutPrompt({
  standingSeconds,
  visible,
  onConfirm,
  onDone,
  onDismiss,
}: Props) {
  const [phase, setPhase]           = useState<Phase>('ask_type');
  const [chosenType, setChosenType] = useState<CheckoutType | null>(null);
  const [waitSeconds, setWaitSeconds] = useState(0);
  const timerRef = useRef<ReturnType<typeof setInterval> | null>(null);
  const slideAnim = useRef(new Animated.Value(300)).current;

  // ── Animation ────────────────────────────────────────────
  useEffect(() => {
    if (visible) {
      setPhase('ask_type');
      setWaitSeconds(0);
      Animated.spring(slideAnim, {
        toValue: 0,
        useNativeDriver: true,
        tension: 65,
        friction: 11,
      }).start();
    } else {
      Animated.timing(slideAnim, {
        toValue: 300,
        duration: 200,
        useNativeDriver: true,
      }).start();
    }
  }, [visible]);

  // ── Timer (מתחיל אחרי בחירת סוג) ──────────────────────
  useEffect(() => {
    if (phase === 'timing') {
      timerRef.current = setInterval(() =>
        setWaitSeconds(s => s + 1), 1000);
    } else {
      if (timerRef.current) clearInterval(timerRef.current);
    }
    return () => { if (timerRef.current) clearInterval(timerRef.current); };
  }, [phase]);

  // ── Handlers ─────────────────────────────────────────────

  const handleTypeChosen = useCallback((type: CheckoutType) => {
    setChosenType(type);
    setPhase('timing');
    onConfirm(type, standingSeconds);
  }, [standingSeconds, onConfirm]);

  const handleDone = useCallback(() => {
    if (!chosenType) return;
    const waitMin = (waitSeconds + standingSeconds) / 60;
    onDone(chosenType, Math.round(waitMin * 10) / 10);
    setPhase('hidden');
  }, [chosenType, waitSeconds, standingSeconds, onDone]);

  const handleDismiss = useCallback(() => {
    setPhase('hidden');
    onDismiss();
  }, [onDismiss]);

  if (!visible && phase === 'hidden') return null;

  // ── Render ────────────────────────────────────────────────

  return (
    <Modal
      transparent
      animationType="none"
      visible={visible}
      onRequestClose={handleDismiss}
    >
      <Pressable style={styles.backdrop} onPress={handleDismiss} />

      <Animated.View
        style={[styles.sheet, { transform: [{ translateY: slideAnim }] }]}
      >
        {phase === 'ask_type' ? (
          <AskTypeView
            onChosen={handleTypeChosen}
            onDismiss={handleDismiss}
          />
        ) : (
          <TimingView
            type={chosenType!}
            waitSeconds={waitSeconds}
            onDone={handleDone}
          />
        )}
      </Animated.View>
    </Modal>
  );
}

// ── AskTypeView ───────────────────────────────────────────────

function AskTypeView({
  onChosen,
  onDismiss,
}: {
  onChosen: (t: CheckoutType) => void;
  onDismiss: () => void;
}) {
  return (
    <View>
      <Text style={styles.title}>הגעת לקופה?</Text>
      <Text style={styles.subtitle}>בחר סוג כדי שנמדוד בשבילך</Text>

      <View style={styles.buttonRow}>
        <LaneButton
          emoji="🧾"
          label="קופה רגילה"
          onPress={() => onChosen('regular')}
        />
        <LaneButton
          emoji="⚡"
          label="קופה מהירה"
          onPress={() => onChosen('express')}
        />
        <LaneButton
          emoji="🤖"
          label="קופה עצמאית"
          onPress={() => onChosen('self')}
        />
      </View>

      <Pressable onPress={onDismiss} style={styles.dismissBtn}>
        <Text style={styles.dismissText}>לא, אני עדיין קונה</Text>
      </Pressable>
    </View>
  );
}

// ── TimingView ────────────────────────────────────────────────

function TimingView({
  type,
  waitSeconds,
  onDone,
}: {
  type: CheckoutType;
  waitSeconds: number;
  onDone: () => void;
}) {
  const label: Record<CheckoutType, string> = {
    regular: 'קופה רגילה',
    express: 'קופה מהירה',
    self:    'קופה עצמאית',
  };

  const mins = Math.floor(waitSeconds / 60);
  const secs = waitSeconds % 60;

  return (
    <View style={styles.timingView}>
      <Text style={styles.timingLabel}>{label[type]}</Text>
      <Text style={styles.timer}>
        {mins}:{secs.toString().padStart(2, '0')}
      </Text>
      <Text style={styles.timerHint}>ממתין בתור…</Text>

      <Pressable onPress={onDone} style={styles.doneBtn}>
        <Text style={styles.doneBtnText}>✅ שילמתי — סיימתי</Text>
      </Pressable>
    </View>
  );
}

// ── LaneButton ────────────────────────────────────────────────

function LaneButton({
  emoji,
  label,
  onPress,
}: {
  emoji: string;
  label: string;
  onPress: () => void;
}) {
  return (
    <Pressable
      onPress={onPress}
      style={({ pressed }) => [
        styles.laneBtn,
        pressed && styles.laneBtnPressed,
      ]}
    >
      <Text style={styles.laneEmoji}>{emoji}</Text>
      <Text style={styles.laneLabel}>{label}</Text>
    </Pressable>
  );
}

// ── Styles ────────────────────────────────────────────────────

const styles = StyleSheet.create({
  backdrop: {
    flex: 1,
    backgroundColor: 'rgba(0,0,0,0.45)',
  },
  sheet: {
    position: 'absolute',
    bottom: 0,
    left: 0,
    right: 0,
    backgroundColor: '#0f1a2d',
    borderTopLeftRadius: 20,
    borderTopRightRadius: 20,
    padding: 24,
    paddingBottom: 36,
    borderTopWidth: 1,
    borderColor: '#1f2a44',
  },
  title: {
    color: '#e5e7eb',
    fontSize: 20,
    fontWeight: '800',
    textAlign: 'center',
    marginBottom: 4,
  },
  subtitle: {
    color: '#9ca3af',
    fontSize: 13,
    textAlign: 'center',
    marginBottom: 20,
  },
  buttonRow: {
    flexDirection: 'row',
    justifyContent: 'space-between',
    gap: 10,
  },
  laneBtn: {
    flex: 1,
    backgroundColor: '#13203a',
    borderWidth: 1,
    borderColor: '#2a375a',
    borderRadius: 14,
    padding: 14,
    alignItems: 'center',
    gap: 6,
  },
  laneBtnPressed: {
    backgroundColor: '#1a2d4a',
    borderColor: '#22c55e',
  },
  laneEmoji: {
    fontSize: 24,
  },
  laneLabel: {
    color: '#e5e7eb',
    fontSize: 12,
    fontWeight: '600',
    textAlign: 'center',
  },
  dismissBtn: {
    marginTop: 16,
    alignItems: 'center',
    padding: 10,
  },
  dismissText: {
    color: '#6b7280',
    fontSize: 13,
  },
  // Timing phase
  timingView: {
    alignItems: 'center',
    gap: 8,
  },
  timingLabel: {
    color: '#9ca3af',
    fontSize: 14,
  },
  timer: {
    color: '#22c55e',
    fontSize: 52,
    fontWeight: '900',
    fontVariant: ['tabular-nums'],
  },
  timerHint: {
    color: '#6b7280',
    fontSize: 12,
    marginBottom: 16,
  },
  doneBtn: {
    backgroundColor: '#0f2a1a',
    borderWidth: 1,
    borderColor: '#22c55e',
    borderRadius: 14,
    paddingVertical: 14,
    paddingHorizontal: 32,
    width: '100%',
    alignItems: 'center',
  },
  doneBtnText: {
    color: '#22c55e',
    fontSize: 16,
    fontWeight: '700',
  },
});
