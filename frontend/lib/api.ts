import type {
  AuthResponse, ShoppingListItem, ListSummary,
  PredictResponse, NavigationResponse, QueueStatus,
  QueueHistoryBucket, Store, UserProfile, HeadingToCheckoutResponse,
  ProductSearchResult, ProductPrices, ChainRegistryEntry,
  ClubDto, CatalogPage, StoreCoverageGapsResponse,
} from '../types/api';

export const API_BASE =
  process.env.NEXT_PUBLIC_API_BASE ?? 'http://localhost:5000';

// ── Token storage (memory only — not localStorage) ────────────
let _accessToken = '';
let _refreshing: Promise<string> | null = null;

export const tokenStore = {
  get: () => _accessToken,
  set: (t: string) => { _accessToken = t; },
  clear: () => { _accessToken = ''; },
};

// ── Error class ───────────────────────────────────────────────
export class ApiError extends Error {
  constructor(public status: number, message: string) {
    super(message);
    this.name = 'ApiError';
  }
}

// ── Core fetch wrapper ────────────────────────────────────────
interface RequestOptions extends RequestInit {
  skipAuth?: boolean;
  skipRefresh?: boolean;
  retries?: number;
}

async function request<T>(path: string, opts: RequestOptions = {}): Promise<T> {
  const { skipAuth, skipRefresh, retries = 1, ...init } = opts;
  const token = tokenStore.get();

  const headers: Record<string, string> = {
    'Content-Type': 'application/json',
    ...(init.headers as Record<string, string> | undefined),
  };
  if (token && !skipAuth) headers['Authorization'] = `Bearer ${token}`;

  const res = await fetch(`${API_BASE}${path}`, {
    ...init,
    headers,
    credentials: 'include',
  });

  // 401 → try refresh once
  if (res.status === 401 && !skipAuth && !skipRefresh) {
    try {
      const newToken = await refreshTokenOnce();
      return request<T>(path, {
        ...opts,
        skipRefresh: true,
        headers: { ...headers, Authorization: `Bearer ${newToken}` },
      });
    } catch {
      tokenStore.clear();
      if (typeof window !== 'undefined') {
        window.dispatchEvent(new Event('sw:unauthorized'));
      }
      throw new ApiError(401, 'פג תוקף הסשן — נא להתחבר שוב');
    }
  }

  // Retry on server errors
  if (!res.ok && retries > 0 && res.status >= 500) {
    await new Promise((r) => setTimeout(r, 800));
    return request<T>(path, { ...opts, retries: retries - 1 });
  }

  if (!res.ok) {
    const text = await res.text().catch(() => res.statusText);
    throw new ApiError(res.status, text);
  }

  if (res.status === 204) return undefined as T;
  return res.json() as Promise<T>;
}

async function refreshTokenOnce(): Promise<string> {
  if (_refreshing) return _refreshing;
  _refreshing = (async () => {
    try {
      const data = await request<AuthResponse>('/api/auth/refresh', {
        method: 'POST',
        skipRefresh: true,
        skipAuth: true,
      });
      tokenStore.set(data.accessToken);
      return data.accessToken;
    } finally {
      _refreshing = null;
    }
  })();
  return _refreshing;
}

// ── Auth ──────────────────────────────────────────────────────
export const authApi = {
  login: (email: string, password: string) =>
    request<AuthResponse>('/api/auth/login', {
      method: 'POST', skipAuth: true,
      body: JSON.stringify({ email, password }),
    }),

  register: (email: string, password: string, displayName?: string) =>
    request<AuthResponse>('/api/auth/register', {
      method: 'POST', skipAuth: true,
      body: JSON.stringify({ email, password, displayName }),
    }),

  refresh: refreshTokenOnce,

  logout: () => request<void>('/api/auth/logout', { method: 'POST' }),
};

// ── Shopping List ─────────────────────────────────────────────
export const listApi = {
  // V19: get all lists for current user
  getLists: () =>
    request<{ listId: number; listName: string; itemCount: number }[]>('/api/shopping-list'),

  // V19: create a new list
  createList: (name?: string) =>
    request<{ listId: number; listName: string }>('/api/shopping-list', {
      method: 'POST', body: JSON.stringify({ name: name ?? 'הרשימה שלי' }),
    }),

  getItems: (listId: number) =>
    request<ShoppingListItem[]>(`/api/shopping-list/${listId}/items`),

  updateStatus: (itemId: number, status: ShoppingListItem['itemStatus']) =>
    request<{ itemId: number; status: string }>(
      `/api/shopping-list/item/${itemId}/status`,
      { method: 'PATCH', body: JSON.stringify({ status }) }
    ),

  addItem: (listId: number, productId: number, quantity: number) =>
    request<ShoppingListItem>(`/api/shopping-list/${listId}/items`, {
      method: 'POST', body: JSON.stringify({ productId, quantity }),
    }),

  removeItem: (listId: number, itemId: number) =>
    request<void>(`/api/shopping-list/${listId}/items/${itemId}`, { method: 'DELETE' }),

  clearList: (listId: number) =>
    request<void>(`/api/shopping-list/${listId}/items`, { method: 'DELETE' }),

  updateQuantity: (itemId: number, quantity: number) =>
    request<ShoppingListItem>(`/api/shopping-list/item/${itemId}/quantity`, {
      method: 'PATCH', body: JSON.stringify({ quantity }),
    }),

  getSummary: (listId: number) =>
    request<ListSummary>(`/api/shopping-list/${listId}/summary`),

  headingToCheckout: (listId: number, visitId?: number) =>
    request<HeadingToCheckoutResponse>(
      `/api/shopping-list/${listId}/heading-to-checkout`,
      { method: 'POST', body: JSON.stringify({ visitId: visitId ?? null }) }
    ),
};

// ── Predict ───────────────────────────────────────────────────
export const predictApi = {
  predict: (listId: number, scenario = 0, sortMode = 0, city?: string, applyClubs = false) =>
    request<PredictResponse>('/api/predict', {
      method: 'POST',
      body: JSON.stringify({ listId, scenario, sortMode, city, applyClubs }),
    }),
};

// ── Queue ─────────────────────────────────────────────────────
export const queueApi = {
  status: (storeId: number) =>
    request<QueueStatus>(`/api/queue/status?storeId=${storeId}`),

  history: (storeId: number, hours = 24) =>
    request<QueueHistoryBucket[]>(`/api/queue/history?storeId=${storeId}&hours=${hours}`),

  report: (storeId: number, waitLevel: number, actualWaitMin?: number) =>
    request<void>('/api/queue/report', {
      method: 'POST',
      body: JSON.stringify({ storeId, waitLevel, actualWaitMin }),
    }),
};

// ── Navigation ────────────────────────────────────────────────
export const navApi = {
  getRoute: (storeId: number, listId: number) =>
    request<NavigationResponse>(`/api/navigation?storeId=${storeId}&listId=${listId}`),
};

// ── Stores ────────────────────────────────────────────────────
// ── Products ──────────────────────────────────────────────────
export const productsApi = {
  search: (q: string, limit = 20) =>
    request<ProductSearchResult[]>(`/api/products/search?q=${encodeURIComponent(q)}&limit=${limit}`),

  suggest: (q: string, limit = 10) =>
    request<ProductSearchResult[]>(`/api/products/suggest?q=${encodeURIComponent(q)}&limit=${limit}`, { skipAuth: true }),

  catalog: (params: {
    q?: string; chainId?: number; city?: string;
    hasPrice?: boolean; hasPromo?: boolean;
    minPrice?: number; maxPrice?: number;
    categoryId?: number; page?: number; pageSize?: number;
  } = {}) => {
    const p = new URLSearchParams();
    if (params.q)            p.set('q', params.q);
    if (params.chainId)      p.set('chainId', String(params.chainId));
    if (params.city)         p.set('city', params.city);
    if (params.hasPrice != null) p.set('hasPrice', String(params.hasPrice));
    if (params.hasPromo)     p.set('hasPromo', 'true');
    if (params.minPrice != null) p.set('minPrice', String(params.minPrice));
    if (params.maxPrice != null) p.set('maxPrice', String(params.maxPrice));
    if (params.categoryId)   p.set('categoryId', String(params.categoryId));
    if (params.page)         p.set('page', String(params.page));
    if (params.pageSize)     p.set('pageSize', String(params.pageSize));
    return request<CatalogPage>(`/api/products/catalog?${p}`, { skipAuth: true });
  },

  getById: (productId: number) =>
    request<ProductSearchResult>(`/api/products/${productId}`),

  prices: (productId: number, city?: string, limit = 30) =>
    request<ProductPrices>(
      `/api/products/${productId}/prices?limit=${limit}${city ? `&city=${encodeURIComponent(city)}` : ''}`),
};

// ── Stores ────────────────────────────────────────────────────
export const storesApi = {
  list: (city?: string) =>
    request<Store[]>(`/api/stores${city ? `?city=${encodeURIComponent(city)}` : ''}`),
  cities: () =>
    request<{ city: string; count: number }[]>('/api/stores/cities'),
  nearestCity: (lat: number, lng: number) =>
    request<{ city: string | null }>(`/api/stores/nearest-city?lat=${lat}&lng=${lng}`),
};

// ── Profile ───────────────────────────────────────────────────
export const profileApi = {
  get: () => request<UserProfile>('/api/profile'),
  update: (data: Partial<UserProfile>) =>
    request<UserProfile>('/api/profile', {
      method: 'PATCH', body: JSON.stringify(data),
    }),
};

// ── Clubs (user loyalty cards — V014) ────────────────────────
export const clubsApi = {
  list: () =>
    request<ClubDto[]>('/api/clubs'),

  create: (data: {
    chainId?: number | null;
    clubName: string;
    discountPct?: number | null;
    discountFixed?: number | null;
    minBasketAmount?: number | null;
    notes?: string | null;
    validFrom?: string | null;
    validTo?: string | null;
  }) =>
    request<ClubDto>('/api/clubs', { method: 'POST', body: JSON.stringify(data) }),

  delete: (clubId: number) =>
    request<void>(`/api/clubs/${clubId}`, { method: 'DELETE' }),

  toggle: (clubId: number) =>
    request<{ clubId: number; isActive: boolean }>(`/api/clubs/${clubId}/toggle`, { method: 'PATCH' }),
};

// ── Chain Registry (public — no auth) ────────────────────────
export const chainsApi = {
  list: () => fetch(`${API_BASE}/api/chains`).then((r) => r.json() as Promise<ChainRegistryEntry[]>),
  storeCoverageGaps: () =>
    fetch(`${API_BASE}/api/chains/store-coverage-gaps`)
      .then((r) => r.json() as Promise<StoreCoverageGapsResponse>),
};
