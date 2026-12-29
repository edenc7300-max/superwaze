import type { AnalyticsEvent } from '../types/api';

// ── Simple analytics layer ────────────────────────────────────
// Fires events to console in dev, to your analytics provider in prod.
// Swap the `send` function to integrate Mixpanel / PostHog / GA4.

function send(event: AnalyticsEvent) {
  if (process.env.NODE_ENV === 'development') {
    // eslint-disable-next-line no-console
    console.warn('[analytics]', event.name, event);
    return;
  }
  // Production: send to backend funnel endpoint or third-party
  // Example: posthog.capture(event.name, event)
  fetch('/api/analytics', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(event),
    keepalive: true,
  }).catch(() => {/* silent */});
}

export const analytics = {
  track: (event: AnalyticsEvent) => send(event),
};
