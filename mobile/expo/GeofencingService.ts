// הסבר בעברית:
// Geofencing חינמי ב-Expo:
// - expo-location + expo-task-manager + expo-secure-store
// - רושמים geofence ברדיוס 50 מטר סביב סניף
// - כשיש ENTER ברקע -> POST ל-/api/queue/arrival עם JWT
import * as Location from "expo-location";
import * as TaskManager from "expo-task-manager";
import * as SecureStore from "expo-secure-store";

const TASK_NAME = "SUPERWAZE_GEOFENCE_TASK";
const KEY_API_BASE = "sw_api_base";
const KEY_ACCESS = "sw_access_token";

export type GeofenceStore = {
  storeId: number;
  latitude: number;
  longitude: number;
  radiusMeters?: number; // default 50
};

export async function configureGeofencing(cfg: { apiBaseUrl: string; accessToken?: string }) {
  await SecureStore.setItemAsync(KEY_API_BASE, cfg.apiBaseUrl);
  if (cfg.accessToken) await SecureStore.setItemAsync(KEY_ACCESS, cfg.accessToken);
}

async function postArrival(storeId: number) {
  const apiBaseUrl = (await SecureStore.getItemAsync(KEY_API_BASE)) ?? "";
  if (!apiBaseUrl) return;

  const token = (await SecureStore.getItemAsync(KEY_ACCESS)) ?? "";

  const doPost = async (accessToken: string): Promise<number> => {
    const headers: Record<string, string> = { "Content-Type": "application/json" };
    if (accessToken) headers["Authorization"] = `Bearer ${accessToken}`;
    const res = await fetch(`${apiBaseUrl}/api/queue/arrival`, {
      method: "POST",
      headers,
      body: JSON.stringify({ storeId }),
      credentials: "include", // send HttpOnly refresh cookie
    });
    return res.status;
  };

  try {
    const status = await doPost(token);

    if (status === 401) {
      // Access token expired — attempt silent refresh via HttpOnly cookie
      const refreshRes = await fetch(`${apiBaseUrl}/api/auth/refresh`, {
        method: "POST",
        credentials: "include",
      });
      if (refreshRes.ok) {
        const body = await refreshRes.json();
        const newToken: string = body?.accessToken ?? "";
        if (newToken) {
          await SecureStore.setItemAsync(KEY_ACCESS, newToken);
          await doPost(newToken); // retry with fresh token
        }
      }
    }
  } catch {
    // Don't crash background task
  }
}

TaskManager.defineTask(TASK_NAME, async ({ data, error }) => {
  if (error || !data) return;
  const { eventType, region } = data as any;
  if (!region) return;

  if (eventType === Location.GeofencingEventType.Enter) {
    const idStr = String(region.identifier ?? "");
    const storeId = idStr.startsWith("store:") ? Number(idStr.slice(6)) : Number(idStr);
    if (!Number.isFinite(storeId)) return;
    await postArrival(storeId);
  }
});

export async function ensureLocationPermissions(): Promise<boolean> {
  const fg = await Location.requestForegroundPermissionsAsync();
  if (fg.status !== "granted") return false;

  const bg = await Location.requestBackgroundPermissionsAsync();
  if (bg.status !== "granted") return false;

  return true;
}

export async function startStoreGeofencing(store: GeofenceStore): Promise<void> {
  const ok = await ensureLocationPermissions();
  if (!ok) throw new Error("Location permissions not granted");

  const radius = store.radiusMeters ?? 50;
  const regions: Location.LocationRegion[] = [
    {
      identifier: `store:${store.storeId}`,
      latitude: store.latitude,
      longitude: store.longitude,
      radius,
      notifyOnEnter: true,
      notifyOnExit: false,
    },
  ];
  await Location.startGeofencingAsync(TASK_NAME, regions);
}

export async function stopGeofencing(): Promise<void> {
  const started = await Location.hasStartedGeofencingAsync(TASK_NAME);
  if (started) await Location.stopGeofencingAsync(TASK_NAME);
}