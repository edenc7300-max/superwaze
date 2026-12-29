/** @type {import('tailwindcss').Config} */
module.exports = {
  content: [
    './app/**/*.{ts,tsx}',
    './components/**/*.{ts,tsx}',
    './features/**/*.{ts,tsx}',
    './hooks/**/*.{ts,tsx}',
    './state/**/*.{ts,tsx}',
  ],
  theme: {
    extend: {
      colors: {
        'sw-navy':     'var(--sw-navy)',
        'sw-surface':  'var(--sw-surface)',
        'sw-surface-2':'var(--sw-surface-2)',
        'sw-border':   'var(--sw-border)',
        'sw-text':     'var(--sw-text)',
        'sw-muted':    'var(--sw-muted)',
        'sw-green':    'var(--sw-green)',
        'sw-green-dark':'var(--sw-green-dark)',
      },
      fontFamily: {
        sans: ['Heebo', 'sans-serif'],
        mono: ['JetBrains Mono', 'monospace'],
      },
      animation: {
        'in': 'animate-in 0.2s ease-out',
        'pulse-slow': 'pulse 3s cubic-bezier(0.4, 0, 0.6, 1) infinite',
      },
      borderRadius: {
        'xl': '0.75rem',
        '2xl': '1rem',
      },
    },
  },
  plugins: [],
};
