import { create } from 'zustand';
import { authApi, tokenStore } from '../lib/api';
import { analytics } from '../lib/analytics';
import type { UserProfile } from '../types/api';

interface AuthState {
  isAuthenticated: boolean;
  profile: UserProfile | null;
  login: (email: string, password: string) => Promise<void>;
  register: (email: string, password: string, displayName?: string) => Promise<void>;
  logout: () => Promise<void>;
  setProfile: (p: UserProfile) => void;
  initFromRefresh: () => Promise<boolean>;
}

export const useAuthStore = create<AuthState>((set) => ({
  isAuthenticated: false,
  profile: null,

  login: async (email, password) => {
    const data = await authApi.login(email, password);
    tokenStore.set(data.accessToken);
    set({ isAuthenticated: true });
    analytics.track({ name: 'login', method: 'email' });
  },

  register: async (email, password, displayName) => {
    const data = await authApi.register(email, password, displayName);
    tokenStore.set(data.accessToken);
    set({ isAuthenticated: true });
  },

  logout: async () => {
    try { await authApi.logout(); } catch { /* ignore */ }
    tokenStore.clear();
    set({ isAuthenticated: false, profile: null });
    analytics.track({ name: 'logout' });
  },

  setProfile: (profile) => set({ profile }),

  initFromRefresh: async () => {
    try {
      await authApi.refresh();
      set({ isAuthenticated: true });
      return true;
    } catch {
      return false;
    }
  },
}));
