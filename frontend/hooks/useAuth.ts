'use client';
import { useEffect } from 'react';
import { useRouter } from 'next/navigation';
import { useAuthStore } from '../state/authStore';

export function useAuth(requireAuth = true) {
  const router = useRouter();
  const { isAuthenticated, initFromRefresh } = useAuthStore();

  useEffect(() => {
    // Listen for 401 events from API layer
    const handle = () => router.replace('/login?reason=session_expired');
    window.addEventListener('sw:unauthorized', handle);
    return () => window.removeEventListener('sw:unauthorized', handle);
  }, [router]);

  useEffect(() => {
    if (requireAuth && !isAuthenticated) {
      initFromRefresh().then((ok) => {
        if (!ok) router.replace('/login');
      });
    }
  }, [requireAuth, isAuthenticated, initFromRefresh, router]);

  return useAuthStore();
}
