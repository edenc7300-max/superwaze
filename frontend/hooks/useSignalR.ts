'use client';
import { useEffect, useRef } from 'react';
import { HubConnection, HubConnectionBuilder, LogLevel } from '@microsoft/signalr';
import { tokenStore, API_BASE } from '../lib/api';
import { toast } from '../state/uiStore';

interface QueueUpdatedPayload {
  storeId: number;
  waitLevel: number;
  meanMinutes: number;
}

export function useSignalR(
  storeIds: number[],
  onQueueUpdate: (payload: QueueUpdatedPayload) => void
) {
  const hubRef = useRef<HubConnection | null>(null);
  const onUpdateRef = useRef(onQueueUpdate);
  onUpdateRef.current = onQueueUpdate;

  useEffect(() => {
    if (storeIds.length === 0) return;
    const token = tokenStore.get();
    if (!token) return;

    const hub = new HubConnectionBuilder()
      .withUrl(`${API_BASE}/hubs/store-activity`, {
        accessTokenFactory: () => tokenStore.get(),
      })
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();

    hub.on('QueueUpdated', (payload: QueueUpdatedPayload) => {
      onUpdateRef.current(payload);
    });

    hub.start()
      .then(async () => {
        for (const id of storeIds) {
          await hub.invoke('JoinStoreGroup', id).catch(() => {});
        }
      })
      .catch(() => {
        toast.warning('עדכוני תור בזמן אמת לא זמינים');
      });

    hubRef.current = hub;

    return () => {
      hub.stop().catch(() => {});
      hubRef.current = null;
    };
  }, [storeIds.join(',')]); // eslint-disable-line react-hooks/exhaustive-deps
}
