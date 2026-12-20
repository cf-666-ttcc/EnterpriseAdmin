import { useCallback, useContext, useEffect, useRef } from 'react';
import { useQueryClient, type QueryKey } from '@tanstack/react-query';
import { RealtimeContext } from './RealtimeContext';
import type { RealtimeEvent, RealtimeEventHandler } from './types';

export function useRealtimeStatus() {
  const { connectionState, isConnected, reconnectCount } = useContext(RealtimeContext);
  return { connectionState, isConnected, reconnectCount };
}

export function useRealtimeEvent<TPayload = unknown>(
  channel: string,
  event: string,
  handler: RealtimeEventHandler<TPayload>,
  enabled = true,
): void {
  const { subscribe } = useContext(RealtimeContext);
  const handlerRef = useRef(handler);

  useEffect(() => {
    handlerRef.current = handler;
  }, [handler]);

  useEffect(() => {
    if (!enabled) return;
    return subscribe<TPayload>(channel, event, (envelope) => {
      handlerRef.current(envelope);
    });
  }, [channel, enabled, event, subscribe]);
}

export function useRealtimeChannel<TPayload = unknown>(
  channel: string,
  handler: RealtimeEventHandler<TPayload>,
  enabled = true,
): void {
  const { subscribeChannel } = useContext(RealtimeContext);
  const handlerRef = useRef(handler);

  useEffect(() => {
    handlerRef.current = handler;
  }, [handler]);

  useEffect(() => {
    if (!enabled) return;
    return subscribeChannel<TPayload>(channel, (envelope) => {
      handlerRef.current(envelope);
    });
  }, [channel, enabled, subscribeChannel]);
}

export interface RealtimeQueryInvalidationOptions {
  enabled?: boolean;
  invalidateOnReconnect?: boolean;
  onEvent?: (envelope: RealtimeEvent<unknown>) => void;
}

/**
 * Reusable module integration hook: invalidates React Query caches when matching realtime events
 * arrive (and optionally on SignalR reconnect so missed events are reconciled).
 */
export function useRealtimeQueryInvalidation(
  channel: string,
  events: readonly string[] | '*',
  queryKeys: readonly QueryKey[],
  options?: RealtimeQueryInvalidationOptions,
): void {
  const enabled = options?.enabled ?? true;
  const invalidateOnReconnect = options?.invalidateOnReconnect ?? true;
  const queryClient = useQueryClient();
  const { reconnectCount } = useRealtimeStatus();
  const keysRef = useRef(queryKeys);
  const eventsRef = useRef(events);
  const onEventRef = useRef(options?.onEvent);
  const prevReconnectRef = useRef(reconnectCount);
  const lastInvalidationAtRef = useRef<number | null>(null);

  const invalidateMatchingQueries = useCallback((force = false): void => {
    const now = Date.now();
    if (!force && lastInvalidationAtRef.current !== null && now - lastInvalidationAtRef.current < 100) {
      return;
    }
    lastInvalidationAtRef.current = now;
    for (const queryKey of keysRef.current) {
      void queryClient.invalidateQueries({ queryKey });
    }
  }, [queryClient]);

  useEffect(() => {
    keysRef.current = queryKeys;
  }, [queryKeys]);

  useEffect(() => {
    eventsRef.current = events;
  }, [events]);

  useEffect(() => {
    onEventRef.current = options?.onEvent;
  }, [options?.onEvent]);

  useRealtimeChannel(
    channel,
    (envelope) => {
      const targetEvents = eventsRef.current;
      if (targetEvents !== '*' && !targetEvents.includes(envelope.event)) {
        return;
      }
      invalidateMatchingQueries();
      onEventRef.current?.(envelope);
    },
    enabled,
  );

  useEffect(() => {
    if (!enabled || !invalidateOnReconnect) {
      prevReconnectRef.current = reconnectCount;
      return;
    }
    if (reconnectCount > prevReconnectRef.current) {
      invalidateMatchingQueries(true);
    }
    prevReconnectRef.current = reconnectCount;
  }, [enabled, invalidateMatchingQueries, invalidateOnReconnect, reconnectCount]);
}
