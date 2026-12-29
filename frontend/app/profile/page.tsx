'use client';
import { useEffect, useState } from 'react';
import { useRouter } from 'next/navigation';
import { useAuth } from '../../hooks/useAuth';
import { useAuthStore } from '../../state/authStore';
import { AppShell } from '../../components/layout/AppShell';
import { Card, Badge } from '../../components/ui/index';
import { Button } from '../../components/ui/Button';
import { Input } from '../../components/ui/index';
import { toast } from '../../state/uiStore';
import { profileApi, storesApi, clubsApi, chainsApi } from '../../lib/api';
import type { UserProfile, ClubDto, ChainRegistryEntry } from '../../types/api';

const VEHICLES = [
  { id: 1, label: 'רכב פרטי', icon: '🚗' },
  { id: 2, label: 'אופניים', icon: '🚲' },
  { id: 3, label: 'הליכה', icon: '🚶' },
  { id: 4, label: 'תחבורה ציבורית', icon: '🚌' },
];

export default function ProfilePage() {
  useAuth();
  const router = useRouter();
  const { logout } = useAuthStore();
  const [profile, setProfile] = useState<UserProfile | null>(null);
  const [loading, setLoading] = useState(true);
  const [saving, setSaving] = useState(false);
  const [logoutLoading, setLogoutLoading] = useState(false);

  // Editable fields
  const [vehicleTypeId, setVehicleTypeId] = useState(1);
  const [speedFactor, setSpeedFactor] = useState(1.0);
  const [valueOfTime, setValueOfTime] = useState(30);
  const [fuelPrice, setFuelPrice] = useState(7.5);
  const [preferredCity, setPreferredCity] = useState('');
  const [cities, setCities] = useState<string[]>([]);

  // Clubs (V014)
  const [clubs, setClubs] = useState<ClubDto[]>([]);
  const [supportedChains, setSupportedChains] = useState<ChainRegistryEntry[]>([]);
  const [showAddClub, setShowAddClub] = useState(false);
  const [newClubName, setNewClubName] = useState('');
  const [newClubChainId, setNewClubChainId] = useState<number | ''>('');
  const [newClubPct, setNewClubPct] = useState('');
  const [addingClub, setAddingClub] = useState(false);

  useEffect(() => {
    profileApi.get()
      .then((p) => {
        setProfile(p);
        setVehicleTypeId(p.vehicleTypeId);
        setSpeedFactor(p.shoppingSpeedFactor);
        setValueOfTime(p.valueOfTimePerHour);
        setFuelPrice(p.fuelPricePerLiter);
        setPreferredCity(p.preferredCity ?? '');
      })
      .catch(() => toast.error('שגיאה בטעינת הפרופיל'))
      .finally(() => setLoading(false));
    storesApi.cities().then((list) => setCities(list.map((c) => c.city))).catch(() => {});
    clubsApi.list().then(setClubs).catch(() => {});
    chainsApi.list().then((cs) => setSupportedChains(cs.filter((c) => c.status === 'supported'))).catch(() => {});
  }, []);

  async function handleAddClub() {
    if (!newClubName.trim() || !newClubPct) {
      toast.error('יש להזין שם מועדון ואחוז הנחה');
      return;
    }
    const pct = Number(newClubPct);
    if (isNaN(pct) || pct <= 0 || pct > 50) {
      toast.error('אחוז ההנחה חייב להיות בין 0.01 ל-50');
      return;
    }
    setAddingClub(true);
    try {
      const club = await clubsApi.create({
        clubName: newClubName.trim(),
        chainId: newClubChainId !== '' ? Number(newClubChainId) : null,
        discountPct: pct,
      });
      setClubs((prev) => [club, ...prev]);
      setNewClubName('');
      setNewClubChainId('');
      setNewClubPct('');
      setShowAddClub(false);
      toast.success('מועדון נוסף בהצלחה');
    } catch {
      toast.error('שגיאה בהוספת מועדון');
    } finally {
      setAddingClub(false);
    }
  }

  async function handleDeleteClub(clubId: number) {
    try {
      await clubsApi.delete(clubId);
      setClubs((prev) => prev.filter((c) => c.clubId !== clubId));
      toast.success('מועדון הוסר');
    } catch {
      toast.error('שגיאה בהסרת מועדון');
    }
  }

  async function handleToggleClub(clubId: number) {
    try {
      const res = await clubsApi.toggle(clubId);
      setClubs((prev) => prev.map((c) => c.clubId === clubId ? { ...c, isActive: res.isActive } : c));
    } catch {
      toast.error('שגיאה');
    }
  }

  async function handleSave() {
    setSaving(true);
    try {
      await profileApi.update({
        vehicleTypeId,
        shoppingSpeedFactor: speedFactor,
        valueOfTimePerHour: valueOfTime,
        fuelPricePerLiter: fuelPrice,
        preferredCity,
      });
      toast.success('הפרופיל עודכן בהצלחה');
    } catch {
      toast.error('שגיאה בשמירה');
    } finally {
      setSaving(false);
    }
  }

  async function handleLogout() {
    setLogoutLoading(true);
    await logout();
    router.replace('/login');
  }

  if (loading) {
    return (
      <AppShell>
        <div className="flex flex-col gap-3">
          {[1, 2, 3].map((i) => (
            <div key={i} className="h-24 bg-sw-surface-2 rounded-2xl animate-pulse" />
          ))}
        </div>
      </AppShell>
    );
  }

  return (
    <AppShell>
      <h1 className="text-xl font-black text-sw-text mb-4">הגדרות</h1>

      {profile && (
        <Card className="mb-3">
          <p className="text-xs text-sw-muted mb-0.5">מחובר כ</p>
          <p className="font-bold text-sw-text">{profile.email}</p>
        </Card>
      )}

      {/* Vehicle type */}
      <Card className="mb-3">
        <p className="text-sm font-bold text-sw-text mb-3">אמצעי תחבורה</p>
        <div className="grid grid-cols-2 gap-2">
          {VEHICLES.map((v) => (
            <button
              key={v.id}
              onClick={() => setVehicleTypeId(v.id)}
              className={`flex items-center gap-2 p-3 rounded-xl border text-sm font-semibold transition-all ${
                vehicleTypeId === v.id
                  ? 'border-sw-green bg-sw-green/10 text-sw-green'
                  : 'border-sw-border text-sw-muted hover:text-sw-text'
              }`}
            >
              <span className="text-xl">{v.icon}</span>
              {v.label}
            </button>
          ))}
        </div>
      </Card>

      {/* Speed + economics */}
      <Card className="mb-3">
        <p className="text-sm font-bold text-sw-text mb-3">קצב ועלויות</p>
        <div className="flex flex-col gap-3">
          <div>
            <div className="flex justify-between text-xs mb-1">
              <span className="text-sw-muted">קצב קנייה</span>
              <span className="text-sw-green font-mono-sw">
                {speedFactor < 0.8 ? '🐢 איטי' : speedFactor > 1.2 ? '🐇 מהיר' : '👤 רגיל'}
              </span>
            </div>
            <input
              type="range" min={0.5} max={2} step={0.1}
              value={speedFactor}
              onChange={(e) => setSpeedFactor(Number(e.target.value))}
              className="w-full accent-sw-green"
            />
          </div>

          <Input
            label="ערך שעה אישי (₪/שעה)"
            type="number"
            value={valueOfTime}
            onChange={(e) => setValueOfTime(Number(e.target.value))}
            min={0} max={500}
          />

          <Input
            label="מחיר דלק (₪/ליטר)"
            type="number"
            step={0.1}
            value={fuelPrice}
            onChange={(e) => setFuelPrice(Number(e.target.value))}
            min={0} max={20}
          />
        </div>
      </Card>

      {/* City preference */}
      <Card className="mb-3">
        <p className="text-sm font-bold text-sw-text mb-3">עיר מועדפת לסניפים</p>
        <select
          value={preferredCity}
          onChange={(e) => setPreferredCity(e.target.value)}
          className="w-full bg-sw-surface-2 border border-sw-border text-sw-text rounded-xl px-3 py-2.5 text-sm appearance-none"
          dir="rtl"
        >
          <option value="">ללא העדפה (הצג מכל הערים)</option>
          {cities.map((cityOpt) => (
            <option key={cityOpt} value={cityOpt}>{cityOpt}</option>
          ))}
        </select>
      </Card>

      <Button fullWidth size="lg" loading={saving} onClick={handleSave} className="mb-3">
        שמור שינויים
      </Button>

      {/* ── Clubs / loyalty cards (V014) ──────────────────────── */}
      <Card className="mb-3">
        <div className="flex items-center justify-between mb-3">
          <div>
            <p className="text-sm font-bold text-sw-text">מועדונים וכרטיסי נאמנות</p>
            <p className="text-xs text-sw-muted mt-0.5">
              הנחות מועדון מוזנות ידנית ולא מאומתות — תווית &quot;לפי הגדרת המשתמש&quot; תוצג תמיד
            </p>
          </div>
          <button
            onClick={() => setShowAddClub((v) => !v)}
            className="text-sw-green text-sm font-semibold hover:text-sw-green/80 transition-colors"
          >
            {showAddClub ? 'ביטול' : '+ הוסף'}
          </button>
        </div>

        {showAddClub && (
          <div className="bg-sw-surface-2 rounded-xl p-3 mb-3 flex flex-col gap-2">
            <Input
              label="שם המועדון"
              value={newClubName}
              onChange={(e) => setNewClubName(e.target.value)}
              placeholder="למשל: מועדון שופרסל"
            />
            <div>
              <label className="text-sm font-medium text-sw-muted block mb-1.5">רשת (אופציונלי)</label>
              <select
                dir="rtl"
                value={newClubChainId}
                onChange={(e) => setNewClubChainId(e.target.value === '' ? '' : Number(e.target.value))}
                className="w-full bg-sw-surface border border-sw-border text-sw-text rounded-xl px-3 py-2.5 text-sm appearance-none"
              >
                <option value="">כל הרשתות</option>
                {supportedChains.map((c) => (
                  <option key={c.chainId} value={c.chainId}>{c.chainName}</option>
                ))}
              </select>
            </div>
            <Input
              label="אחוז הנחה (%)"
              type="number"
              value={newClubPct}
              onChange={(e) => setNewClubPct(e.target.value)}
              min={0.01} max={50} step={0.5}
              placeholder="למשל: 5"
            />
            <p className="text-[11px] text-yellow-400/80">
              ⚠ הנחה זו לפי הגדרת המשתמש בלבד — לא ניתן לאמת מול הרשת. לא ניתן לשלב עם מבצעים ללא אימות.
            </p>
            <Button size="sm" loading={addingClub} onClick={handleAddClub}>
              הוסף מועדון
            </Button>
          </div>
        )}

        {clubs.length === 0 ? (
          <p className="text-xs text-sw-muted text-center py-3">אין מועדונים מוגדרים</p>
        ) : (
          <div className="flex flex-col gap-2">
            {clubs.map((club) => (
              <div
                key={club.clubId}
                className={`flex items-center justify-between gap-2 rounded-xl border px-3 py-2.5 transition-all ${
                  club.isActive ? 'border-sw-border' : 'border-sw-border/30 opacity-50'
                }`}
              >
                <div className="min-w-0">
                  <p className="text-sm font-semibold text-sw-text truncate">{club.clubName}</p>
                  <div className="flex items-center gap-1.5 mt-0.5 flex-wrap">
                    {club.chainName && (
                      <Badge variant="blue">{club.chainName}</Badge>
                    )}
                    {club.discountPct != null && (
                      <span className="text-xs text-sw-green font-mono-sw">{club.discountPct}% הנחה</span>
                    )}
                    {club.discountFixed != null && (
                      <span className="text-xs text-sw-green font-mono-sw">₪{club.discountFixed} הנחה</span>
                    )}
                    <Badge variant="yellow">לפי הגדרת המשתמש</Badge>
                  </div>
                </div>
                <div className="flex items-center gap-2 shrink-0">
                  <button
                    onClick={() => handleToggleClub(club.clubId)}
                    className={`text-xs px-2 py-1 rounded-lg border transition-colors ${
                      club.isActive
                        ? 'border-sw-green/40 text-sw-green hover:bg-sw-green/10'
                        : 'border-sw-border text-sw-muted hover:text-sw-text'
                    }`}
                  >
                    {club.isActive ? 'פעיל' : 'כבוי'}
                  </button>
                  <button
                    onClick={() => handleDeleteClub(club.clubId)}
                    className="text-sw-muted hover:text-red-400 transition-colors text-sm"
                    aria-label="מחק מועדון"
                  >
                    ✕
                  </button>
                </div>
              </div>
            ))}
          </div>
        )}
      </Card>

      <Button
        fullWidth
        variant="danger"
        size="lg"
        loading={logoutLoading}
        onClick={handleLogout}
      >
        התנתקות
      </Button>
    </AppShell>
  );
}
