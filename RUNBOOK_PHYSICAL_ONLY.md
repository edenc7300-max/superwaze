# Manual-only steps
1) Set ENV: SUPERWAZE_POSTGRES, SUPERWAZE_JWT_KEY, (optional) SUPERWAZE_REDIS, and SUPERWAZE_DB for python.
2) Create PostgreSQL DB 'superwaze' and run db/schema_postgres.sql + db/seed_all_chains_and_ashdod.sql.
3) Run backend (dotnet run) and frontend (npm dev).
4) For CHP-scale: collect official transparency URLs per chain and schedule nightly ETL at 04:00.
5) For mobile: Apple/Google developer accounts + background location permissions + builds.

## Extra: StoresFull/PromosFull
- Run db/promotions_extension.sql once
- Use etl/import_storesfull_stream.py and etl/import_promosfull_stream.py with real files.
