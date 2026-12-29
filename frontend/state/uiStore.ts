import { create } from 'zustand';

export type ToastType = 'success' | 'error' | 'info' | 'warning';

export interface Toast {
  id: string;
  message: string;
  type: ToastType;
}

interface UiState {
  toasts: Toast[];
  globalLoading: boolean;
  addToast: (message: string, type?: ToastType, duration?: number) => void;
  removeToast: (id: string) => void;
  setGlobalLoading: (v: boolean) => void;
}

export const useUiStore = create<UiState>((set) => ({
  toasts: [],
  globalLoading: false,

  addToast: (message, type = 'info', duration = 4000) => {
    const id = Math.random().toString(36).slice(2);
    set((s) => ({ toasts: [...s.toasts, { id, message, type }] }));
    setTimeout(() => {
      set((s) => ({ toasts: s.toasts.filter((t) => t.id !== id) }));
    }, duration);
  },

  removeToast: (id) =>
    set((s) => ({ toasts: s.toasts.filter((t) => t.id !== id) })),

  setGlobalLoading: (v) => set({ globalLoading: v }),
}));

// Convenience helpers
export const toast = {
  success: (msg: string) => useUiStore.getState().addToast(msg, 'success'),
  error: (msg: string) => useUiStore.getState().addToast(msg, 'error', 6000),
  info: (msg: string) => useUiStore.getState().addToast(msg, 'info'),
  warning: (msg: string) => useUiStore.getState().addToast(msg, 'warning'),
};
