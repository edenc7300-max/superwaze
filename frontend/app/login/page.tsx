'use client';
import { Suspense, useState } from 'react';
import { useRouter, useSearchParams } from 'next/navigation';
import { useAuthStore } from '../../state/authStore';
import { Button } from '../../components/ui/Button';
import { Input } from '../../components/ui/index';
import { toast } from '../../state/uiStore';
import { ToastContainer } from '../../components/ui/Toast';
import { ApiError } from '../../lib/api';

function LoginForm() {
  const router = useRouter();
  const params = useSearchParams();
  const reason = params.get('reason');
  const { login, register } = useAuthStore();
  const [mode, setMode] = useState<'login' | 'register'>('login');
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [name, setName] = useState('');
  const [loading, setLoading] = useState(false);

  async function handleSubmit() {
    if (!email || !password) { toast.error('נא למלא את כל השדות'); return; }
    setLoading(true);
    try {
      if (mode === 'login') await login(email, password);
      else await register(email, password, name);
      router.replace('/');
    } catch (e) {
      toast.error(e instanceof ApiError ? e.message : 'שגיאה בהתחברות');
    } finally {
      setLoading(false);
    }
  }

  return (
    <div className="min-h-screen bg-sw-navy flex items-center justify-center p-4" dir="rtl">
      <ToastContainer />
      <div className="w-full max-w-sm">
        {/* Logo */}
        <div className="text-center mb-8">
          <h1 className="text-3xl font-black text-sw-text">
            Super<span className="text-sw-green">Waze</span>
          </h1>
          <p className="text-sw-muted text-sm mt-1">קניות חכמות. זמן אמיתי.</p>
        </div>

        {reason === 'session_expired' && (
          <div className="mb-4 p-3 bg-yellow-500/10 border border-yellow-500/30 rounded-xl text-yellow-400 text-sm text-center">
            פג תוקף הסשן — נא להתחבר שוב
          </div>
        )}

        {/* Card */}
        <div className="bg-sw-surface border border-sw-border rounded-2xl p-6">
          {/* Tab toggle */}
          <div className="flex bg-sw-surface-2 rounded-xl p-1 mb-5">
            {(['login', 'register'] as const).map((m) => (
              <button
                key={m}
                onClick={() => setMode(m)}
                className={`flex-1 py-2 text-sm font-semibold rounded-lg transition-all ${
                  mode === m
                    ? 'bg-sw-green text-sw-navy'
                    : 'text-sw-muted hover:text-sw-text'
                }`}
              >
                {m === 'login' ? 'כניסה' : 'הרשמה'}
              </button>
            ))}
          </div>

          <div className="flex flex-col gap-3">
            {mode === 'register' && (
              <Input
                label="שם מלא"
                placeholder="ישראל ישראלי"
                value={name}
                onChange={(e) => setName(e.target.value)}
              />
            )}
            <Input
              label="אימייל"
              type="email"
              placeholder="you@example.com"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
              autoComplete="email"
            />
            <Input
              label="סיסמה"
              type="password"
              placeholder="••••••••"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
              autoComplete={mode === 'login' ? 'current-password' : 'new-password'}
              onKeyDown={(e) => e.key === 'Enter' && handleSubmit()}
            />
            <Button
              fullWidth
              size="lg"
              loading={loading}
              onClick={handleSubmit}
              className="mt-1"
            >
              {mode === 'login' ? 'כניסה' : 'יצירת חשבון'}
            </Button>
          </div>
        </div>
      </div>
    </div>
  );
}

export default function LoginPage() {
  return <Suspense><LoginForm /></Suspense>;
}
