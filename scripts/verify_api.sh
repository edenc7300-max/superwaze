#!/usr/bin/env bash
# SuperWaze end-to-end API verification.
# Usage: bash scripts/verify_api.sh
# Exits non-zero if any check fails. Safe: read-only except creating one throwaway test user/list.
set -u
API="${API_BASE:-http://localhost:5000}"
PASS=0; FAIL=0
ok(){ echo "  ✅ $1"; PASS=$((PASS+1)); }
bad(){ echo "  ❌ $1"; FAIL=$((FAIL+1)); }
q(){ python3 -c "import urllib.parse,sys;print(urllib.parse.quote(sys.argv[1]))" "$1"; }

echo "== 1. Health =="
[ "$(curl -s -o /dev/null -w '%{http_code}' $API/health)" = "200" ] && ok "health 200" || bad "health not 200"

echo "== Register throwaway user =="
EMAIL="verify_$(date +%s)_$$@test.il"
TOKEN=$(curl -s -X POST $API/api/auth/register -H "Content-Type: application/json" \
  -d "{\"email\":\"$EMAIL\",\"password\":\"Test1234!\",\"displayName\":\"V\"}" \
  | python3 -c "import sys,json;print(json.load(sys.stdin).get('accessToken',''))")
[ -n "$TOKEN" ] && ok "register+login" || { bad "register failed"; exit 1; }
AUTH="Authorization: Bearer $TOKEN"

echo "== 2. Product search: barcode 7290004131074 =="
curl -s "$API/api/products/search?q=7290004131074" -H "$AUTH" | python3 -c "
import sys,json;d=json.load(sys.stdin)
sys.exit(0 if any(p['barcode']=='7290004131074' for p in d) else 1)" && ok "barcode resolves to product" || bad "barcode search failed"

echo "== 3. Search excludes demo products =="
curl -s "$API/api/products/search?q=7290000000011" -H "$AUTH" | python3 -c "
import sys,json;d=json.load(sys.stdin);sys.exit(0 if len(d)==0 else 1)" && ok "demo barcode excluded" || bad "demo product searchable"

echo "== 4. /api/products/{id}/prices (2284) =="
curl -s "$API/api/products/2284/prices" -H "$AUTH" | python3 -c "
import sys,json;d=json.load(sys.stdin)
assert d['storeCount']>0, 'no stores'
assert d['minPrice']>0 and d['maxPrice']>=d['minPrice'], 'bad price stats'
assert d['cheapest'] and d['cheapest']['price']==d['minPrice'], 'cheapest mismatch'
assert all('דמו' not in s['branchName'] and 'Pilot' not in s['branchName'] for s in d['stores']), 'demo in prices'
print('    storeCount=%d min=%.2f avg=%.2f max=%.2f cheapest=%s' % (d['storeCount'],d['minPrice'],d['avgPrice'],d['maxPrice'],d['cheapest']['chainName']))
" && ok "product prices endpoint" || bad "product prices endpoint"

echo "== Build a real list (milk 2284 x2, cottage 3106 x1) =="
LID=$(curl -s "$API/api/shopping-list" -H "$AUTH" | python3 -c "import sys,json;d=json.load(sys.stdin);print(d[0]['listId'] if d else '')")
[ -z "$LID" ] && LID=$(curl -s -X POST "$API/api/shopping-list" -H "$AUTH" -H "Content-Type: application/json" -d '{"name":"V"}' | python3 -c "import sys,json;print(json.load(sys.stdin)['listId'])")
curl -s -X POST "$API/api/shopping-list/$LID/items" -H "$AUTH" -H "Content-Type: application/json" -d '{"productId":2284,"quantity":2}' >/dev/null
curl -s -X POST "$API/api/shopping-list/$LID/items" -H "$AUTH" -H "Content-Type: application/json" -d '{"productId":3106,"quantity":1}' >/dev/null

echo "== 5. Quantity update =="
ITEM=$(curl -s "$API/api/shopping-list/$LID/items" -H "$AUTH" | python3 -c "import sys,json;d=json.load(sys.stdin);print(d[0]['itemId'])")
code=$(curl -s -o /dev/null -w '%{http_code}' -X PATCH "$API/api/shopping-list/item/$ITEM/quantity" -H "$AUTH" -H "Content-Type: application/json" -d '{"quantity":3}')
[ "$code" = "200" ] && ok "quantity update 200" || bad "quantity update $code"

echo "== 6. Predict: new fields, basket>0, no demo =="
curl -s -X POST "$API/api/predict" -H "$AUTH" -H "Content-Type: application/json" -d "{\"listId\":$LID,\"scenario\":0,\"sortMode\":0}" | python3 -c "
import sys,json;d=json.load(sys.stdin);s=d['stores']
assert s, 'no stores'
f=s[0]
for k in ['coveredCount','missingCount','items','missingItems']: assert k in f, 'missing field '+k
assert all(x['basketCost']>0 for x in s), 'basketCost<=0'
assert not any('דמו' in x['branchName'] or 'Pilot' in x['branchName'] for x in s), 'demo store'
milk=[it for it in f['items'] if it['barcode']=='7290004131074']
print('    stores=%d top=%s basket=%.2f covered=%d missing=%d' % (len(s),f['branchName'],f['basketCost'],f['coveredCount'],f['missingCount']))
" && ok "predict new fields + basket>0 + no demo" || bad "predict checks"

echo "== 7. City-filtered predict (תל אביב-יפו) =="
curl -s -X POST "$API/api/predict" -H "$AUTH" -H "Content-Type: application/json" -d "{\"listId\":$LID,\"scenario\":0,\"sortMode\":1,\"city\":\"תל אביב-יפו\"}" | python3 -c "
import sys,json;d=json.load(sys.stdin);s=d['stores']
assert s and all(x['city']=='תל אביב-יפו' for x in s), 'city filter broken'
print('    TA stores:',len(s))
" && ok "city filter" || bad "city filter"

echo "== 8b. Product prices with city filter (תל אביב-יפו) =="
curl -s "$API/api/products/2284/prices?city=$(q 'תל אביב-יפו')" -H "$AUTH" | python3 -c "
import sys,json;d=json.load(sys.stdin)
assert d['storeCount']>0, 'no TA stores'
assert 'unit' in d and d['unit'], 'missing unit'
print('    TA storeCount=%d unit=%s' % (d['storeCount'], d['unit']))
" && ok "product prices city filter + unit" || bad "product prices city filter"

echo "== 8c. Clear list (scoped to throwaway list) =="
cc=$(curl -s -o /dev/null -w '%{http_code}' -X DELETE "$API/api/shopping-list/$LID/items" -H "$AUTH")
remain=$(curl -s "$API/api/shopping-list/$LID/items" -H "$AUTH" | python3 -c "import sys,json;print(len(json.load(sys.stdin)))")
[ "$cc" = "204" ] && [ "$remain" = "0" ] && ok "clear list ($cc, 0 items remain)" || bad "clear list (code=$cc remain=$remain)"

echo "== 8. No 5xx across endpoints =="
bad5=0
for u in "/health" "/api/stores" "/api/stores/cities" "/api/products/search?q=$(q 'חלב')" "/api/products/2284" "/api/products/2284/prices" "/api/shopping-list/$LID/items"; do
  c=$(curl -s -o /dev/null -w '%{http_code}' "$API$u" -H "$AUTH"); [ "${c:0:1}" = "5" ] && { echo "    5xx: $u -> $c"; bad5=1; }
done
[ $bad5 = 0 ] && ok "no 5xx" || bad "5xx present"

echo ""
echo "==== RESULT: $PASS passed, $FAIL failed ===="
exit $FAIL
