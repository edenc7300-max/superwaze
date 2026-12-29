# 📘 מדריך מפתחים — SuperWaze v17

## מה זה SuperWaze
פלטפורמת השוואת מחירים וזמני תור בסופרמרקטים בזמן אמת.

- **Backend**: ASP.NET Core 8 + PostgreSQL + Redis + SignalR
- **Frontend**: Next.js 14 + Zustand + Tailwind CSS
- **ETL**: Python — שואב מחירים ומבצעים מכל רשתות ישראל לילי
- **Mobile**: Expo (שלד מוכן, ראה `mobile/expo/README_EXPO.md`)

---

## מבנה תיקיות

```
sw_v17/
├── backend/SuperWaze.Api/
│   ├── Controllers/          8 controllers
│   ├── Services/             Queue, Promo, Navigation, Basket, Checkout
│   ├── Domain/               Entities, Enums
│   ├── Middleware/           GlobalExceptionMiddleware
│   └── Validation/           FluentValidation
├── frontend/
│   ├── app/                  Next.js App Router pages
│   │   ├── page.tsx          רשימת קניות
│   │   ├── predict/          השוואת סניפים
│   │   ├── navigation/       ניווט בסניף
│   │   ├── profile/          הגדרות משתמש
│   │   └── login/            כניסה / הרשמה
│   ├── components/ui/        Button, Card, Badge, Skeleton, Input, Toast
│   ├── components/layout/    AppShell, BottomNav
│   ├── hooks/                useAuth, useSignalR, useDebounce
│   ├── state/                Zustand: authStore, uiStore, listStore
│   ├── lib/                  api.ts (typed client), analytics.ts
│   └── types/api.ts          TypeScript types for all API responses
├── db/migrations/            V001–V009 ordered SQL migrations
├── etl/                      Python ETL (prices, promos, stores)
├── docker/
│   ├── Dockerfile.api / .frontend
│   ├── docker-compose.yml         dev
│   ├── docker-compose.prod.yml    production + nginx
│   └── nginx.conf                 HTTPS, rate limiting, security headers
└── .github/workflows/
    ├── ci.yml                PR: dotnet test + frontend build + ETL lint
    └── nightly-etl.yml       ETL every night 04:00 IL
```

---

## הרצה מקומית

```bash
# 1. env files
cp backend/.env.example  backend/.env          # מלא ערכים
cp frontend/.env.example frontend/.env.local   # מלא ערכים

# 2. הרץ הכל עם Docker
docker compose -f docker/docker-compose.yml up --build

# 3. migrations (פעם ראשונה)
for f in db/migrations/V00*.sql; do psql "$SUPERWAZE_POSTGRES" -f "$f"; done
psql "$SUPERWAZE_POSTGRES" -f db/seed_all_chains_and_ashdod.sql

# 4. פתח http://localhost:3000
```

### Dev ללא Docker

```bash
# Backend
cd backend && dotnet run --project SuperWaze.Api

# Frontend
cd frontend && npm install && npm run dev

# Tests
dotnet test backend/SuperWaze.sln
```

---

## משתני סביבה

| משתנה | תיאור | חובה |
|-------|--------|------|
| `SUPERWAZE_POSTGRES` | PostgreSQL connection string | ✅ |
| `SUPERWAZE_JWT_KEY` | JWT signing key — min 32 תווים | ✅ |
| `SUPERWAZE_REDIS` | Redis host:port | לא (fallback: memory) |
| `GOOGLE_DISTANCE_MATRIX_KEY` | זמני נסיעה | לא (fallback קבוע) |
| `NEXT_PUBLIC_API_BASE` | URL של ה-API | ✅ |

---

## Security

- **Access token**: memory בלבד (לא localStorage)
- **Refresh token**: HttpOnly cookie (server-set)
- **401 flow**: event → auto refresh → redirect ל-login
- **CORS**: origins מ-config בלבד, לא wildcard
- **Rate limiting**: 30 req/s כללי, 5 req/min על auth

---

## CI/CD

כל PR מריץ:
1. `dotnet test` — 94 בדיקות
2. `npm run type-check` + `npm run lint` + `npm run build`
3. ETL Python lint עם ruff

```bash
# Production deploy
docker compose -f docker/docker-compose.prod.yml up -d
```

---

## Roadmap

- [ ] Migrations runner אוטומטי ב-API startup
- [ ] User profile + product search endpoints
- [ ] Mobile Expo: package.json complete integration
- [ ] Push notifications לעדכוני תור
