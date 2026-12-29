# תזמון ETL (04:00) – דוגמה
## Linux Cron
1) ערוך crontab:
`crontab -e`

2) הוסף:
0 4 * * * /usr/bin/bash /opt/superwaze/scripts/nightly_etl.sh >> /var/log/superwaze_etl.log 2>&1

## nightly_etl.sh (דוגמה)
- מוריד StoresFull/PriceFull/PromosFull לכל רשת
- מריץ import_storesfull_stream.py
- מריץ import_pricesfull_stream.py
- מריץ import_promosfull_stream.py

⚠️ כדי שזה יעבוד באמת אתה חייב לשים URLs אמיתיים לקבצי השקיפות (פעולה פיזית).