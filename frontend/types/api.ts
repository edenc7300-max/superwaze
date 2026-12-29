// ── Auth ─────────────────────────────────────────────────────
export interface AuthResponse {
  accessToken: string;
  expiresInSeconds: number;
}

// ── Shopping List ─────────────────────────────────────────────
export interface ShoppingList {
  listId: number;
  listName: string;
  userId: number;
}

export interface ShoppingListItem {
  itemId: number;
  listId: number;
  productId: number;
  productName: string;
  quantity: number;
  unit: string;
  categoryName: string;
  price?: number;
  itemStatus: 'pending' | 'checked' | 'not_found';
  isWeighted?: boolean;
  manufacturer?: string | null;
}

export interface ListSummary {
  total: number;
  checked: number;
  notFound: number;
  pending: number;
}

// ── Predict / Recommendation ──────────────────────────────────
export interface PromoItem {
  productName: string;
  savings: number;
  promoDescription: string;
}

export interface PromoSummary {
  totalSavings: number;
  promoCount: number;
  topPromos: PromoItem[];
}

export interface LaneQueueEstimate {
  laneType: 'regular' | 'self' | 'express';
  waitMinutes: number;
  source: 'mmC' | 'ewma' | 'default';
  confidence: 'high' | 'medium' | 'low';
}

export interface BasketLine {
  productId: number;
  productName: string;
  barcode: string;
  quantity: number;
  unit: string;
  unitPrice: number;
  lineTotal: number;
  hasPromo: boolean;
  promoSavings: number;
  promoDescription?: string | null;
}

export interface MissingLine {
  productId: number;
  productName: string;
  barcode: string;
  quantity: number;
}

// ── Club Discount (V014 — user-defined, never official) ──────
export interface ClubDiscount {
  savings: number;
  clubName: string;
  discountSource: 'user_defined' | 'admin' | 'official';
  note: string;
}

// ── Club DTO ──────────────────────────────────────────────────
export interface ClubDto {
  clubId: number;
  chainId: number | null;
  chainName: string | null;
  clubName: string;
  discountPct: number | null;
  discountFixed: number | null;
  minBasketAmount: number | null;
  discountSource: 'user_defined' | 'admin' | 'official';
  notes: string | null;
  isActive: boolean;
  validFrom: string | null;
  validTo: string | null;
  createdAt: string;
}

export interface StoreCard {
  storeId: number;
  chainName: string;
  branchName: string;
  city: string;
  travelMinutesOneWay: number;
  inStoreMinutes: number;
  queueMinutes: number;
  totalMinutesRoundTrip: number;
  basketCost: number;
  basketCostRegular: number;
  fuelCost: number;
  timeCost: number;
  netCost: number;
  isBestNet: boolean;
  isCheapest: boolean;
  isFastest: boolean;
  promos: PromoSummary;
  queueByLane: LaneQueueEstimate[];
  coveredCount: number;
  missingCount: number;
  items: BasketLine[];
  missingItems: MissingLine[];
  clubDiscount?: ClubDiscount | null;
}

export interface PredictResponse {
  scenario: number;
  sortMode: number;
  stores: StoreCard[];
}

// ── Navigation ────────────────────────────────────────────────
export interface NavigationStep {
  stepNumber: number;
  zoneCode: string;
  zoneName: string;
  items: string[];
  walkSeconds: number;
}

export interface NavigationResponse {
  storeId: number;
  storeName: string;
  estimatedWalkMinutes: number;
  steps: NavigationStep[];
}

// ── Queue ─────────────────────────────────────────────────────
export interface QueueStatus {
  storeId: number;
  nowUtc: string;
  meanMinutes: number;
  p50Minutes: number;
  p80Minutes: number;
  confidence: 'high' | 'medium' | 'low';
  recentReportCount: number;
  sourceUsed: string;
}

export interface QueueHistoryBucket {
  bucketUtc: string;
  meanMinutes: number;
  p50Minutes: number;
  p80Minutes: number;
  reportCount: number;
}

// ── Store ─────────────────────────────────────────────────────
export interface Store {
  storeId: number;
  chainName: string;
  branchName: string;
  city: string;
  address?: string;
  latitude?: number;
  longitude?: number;
}

// ── Product Search (V19) ──────────────────────────────────────
export interface ProductSearchResult {
  productId: number;
  barcode: string;
  productName: string;
  manufacturer?: string;
  isWeighted: boolean;
  isPrivateLabel: boolean;
  minPrice?: number | null;
  storeCount?: number;
}

// ── Product price comparison (V21) ────────────────────────────
export interface StorePriceRow {
  storeId: number;
  chainName: string;
  branchName: string;
  city: string;
  price: number;
  priceUpdateDate?: string | null;
  address?: string | null;
  promoDescription?: string | null;
}

export interface ChainPriceSummary {
  chainName: string;
  minPrice: number;
  maxPrice: number;
  storeCount: number;
}

export interface ProductPrices {
  product: ProductSearchResult;
  unit: string;
  storeCount: number;
  minPrice?: number | null;
  maxPrice?: number | null;
  avgPrice?: number | null;
  gapAmount?: number | null;
  gapPct?: number | null;
  cheapest?: StorePriceRow | null;
  byChain: ChainPriceSummary[];
  stores: StorePriceRow[];
}

// ── User / Profile ────────────────────────────────────────────
export interface UserProfile {
  userId: number;
  email: string;
  displayName?: string;
  vehicleTypeId: number;
  vehicleTypeName?: string;
  shoppingSpeedFactor: number;
  valueOfTimePerHour: number;
  fuelPricePerLiter: number;
  preferredCity: string;
  preferredCheckout: number;
}

// ── Checkout ──────────────────────────────────────────────────
export interface HeadingToCheckoutResponse {
  newStandingThresholdSeconds: number;
  windowMinutes: number;
  message: string;
}

// ── Analytics events ──────────────────────────────────────────
export type AnalyticsEvent =
  | { name: 'predict_clicked'; listId: number; scenario: number }
  | { name: 'store_selected'; storeId: number; chainName: string }
  | { name: 'navigation_started'; storeId: number }
  | { name: 'queue_reported'; storeId: number; waitLevel: number }
  | { name: 'checkout_initiated'; storeId: number }
  | { name: 'item_added'; productId: number }
  | { name: 'item_status_changed'; itemId: number; status: string }
  | { name: 'login'; method: 'email' }
  | { name: 'logout' };

// ── Catalog (V014) ────────────────────────────────────────────
export interface CatalogPage {
  total: number;
  page: number;
  pageSize: number;
  totalPages: number;
  items: ProductSearchResult[];
}

// ── Chain Registry (Data Coverage page) ──────────────────────
export interface ChainRegistryEntry {
  chainId: number;
  chainName: string;
  chainCode: string;
  chainType: string;
  sourceType: string | null;
  status: 'supported' | 'partial' | 'blocked' | 'unknown';
  blockerReason: string | null;
  storesCount: number;
  productsCount: number;
  pricesCount: number;
  promotionsCount: number;
  lastImportAt: string | null;
}

export interface MissingStoreCoverageRow {
  chainId: number;
  chainName: string;
  chainCode: string;
  storeId: number;
  branchName: string;
  city: string;
  address?: string | null;
  branchCode?: string | null;
}

export interface StoreCoverageGapSummary {
  chainId: number;
  chainName: string;
  chainCode: string;
  missingStoreCount: number;
  sampleStores: MissingStoreCoverageRow[];
}

export interface StoreCoverageGapsResponse {
  totalMissingStores: number;
  chains: StoreCoverageGapSummary[];
}
