import { create } from 'zustand';
import { listApi } from '../lib/api';
import { toast } from './uiStore';
import { analytics } from '../lib/analytics';
import type { ShoppingListItem } from '../types/api';

interface ListState {
  listId: number;
  items: ShoppingListItem[];
  loading: boolean;
  loadItems: (listId: number) => Promise<void>;
  updateStatus: (itemId: number, status: ShoppingListItem['itemStatus']) => Promise<void>;
  removeItem: (itemId: number) => Promise<void>;
  updateQuantity: (itemId: number, quantity: number) => Promise<void>;
  clearList: () => Promise<void>;
}

export const useListStore = create<ListState>((set, get) => ({
  listId: 1,
  items: [],
  loading: false,

  loadItems: async (listId) => {
    set({ loading: true, listId });
    try {
      const items = await listApi.getItems(listId);
      set({ items, loading: false });
    } catch (e) {
      toast.error('שגיאה בטעינת הרשימה');
      set({ loading: false });
    }
  },

  updateStatus: async (itemId, status) => {
    // Optimistic update
    const prev = get().items;
    set((s) => ({
      items: s.items.map((i) => (i.itemId === itemId ? { ...i, itemStatus: status } : i)),
    }));
    try {
      await listApi.updateStatus(itemId, status);
      analytics.track({ name: 'item_status_changed', itemId, status });
    } catch {
      // Rollback
      set({ items: prev });
      toast.error('שגיאה בעדכון הסטטוס');
    }
  },

  removeItem: async (itemId) => {
    const prev = get().items;
    set((s) => ({ items: s.items.filter((i) => i.itemId !== itemId) }));
    try {
      await listApi.removeItem(get().listId, itemId);
    } catch {
      set({ items: prev });
      toast.error('שגיאה במחיקת הפריט');
    }
  },

  updateQuantity: async (itemId, quantity) => {
    const prev = get().items;
    set((s) => ({
      items: s.items.map((i) => (i.itemId === itemId ? { ...i, quantity } : i)),
    }));
    try {
      await listApi.updateQuantity(itemId, quantity);
    } catch {
      set({ items: prev });
      toast.error('שגיאה בעדכון הכמות');
    }
  },

  clearList: async () => {
    const prev = get().items;
    const listId = get().listId;
    set({ items: [] });
    try {
      await listApi.clearList(listId);
      toast.success('הרשימה רוקנה');
    } catch {
      set({ items: prev });
      toast.error('שגיאה בריקון הרשימה');
    }
  },
}));
