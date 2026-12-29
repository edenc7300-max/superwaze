# Expo Mobile (Free Tier)
Install:
- npx create-expo-app superwaze-mobile
- npx expo install expo-location expo-task-manager expo-secure-store

Copy GeofencingService.ts into your Expo app and call:
- configureGeofencing({ apiBaseUrl, accessToken })
- startStoreGeofencing({ storeId, latitude, longitude })