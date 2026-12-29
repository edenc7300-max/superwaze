BEGIN;
CREATE TABLE IF NOT EXISTS promotions(
  promo_id BIGSERIAL PRIMARY KEY,
  store_id INT NOT NULL REFERENCES stores(store_id) ON DELETE CASCADE,
  barcode VARCHAR(50),
  product_id INT REFERENCES products(product_id),
  promo_type VARCHAR(30) NOT NULL, -- PRICE_CUT / MULTI_BUY / OTHER
  description TEXT,
  start_date DATE,
  end_date DATE,
  raw_json JSONB,
  updated_at TIMESTAMP DEFAULT NOW()
);
CREATE INDEX IF NOT EXISTS idx_promotions_store ON promotions(store_id);
CREATE INDEX IF NOT EXISTS idx_promotions_dates ON promotions(start_date, end_date);
COMMIT;