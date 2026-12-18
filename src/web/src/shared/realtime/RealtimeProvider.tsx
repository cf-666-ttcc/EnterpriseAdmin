import React, { useCallback, useEffect, useMemo, useState, useSyncExternalStore } from 'react';
import { REALTIME_HUB_PATH, RealtimeClient, type HubConnectionFactory } from './realtimeClient';
import { RealtimeContext } from './RealtimeContext';
import type {
  RealtimeContextValue,
  RealtimeEventHandler,
} from './types';

export interface RealtimeProviderProps {
  enabled: boolean;
  sessionKey?: string | number | null;
  hubUrl?: string;
  connectionFactory?: HubConnectionFactory;
  children: React.ReactNode;
}

export const RealtimeProvider: React.FC<RealtimeProviderProps> = ({
  enabled,
  sessionKey = null,
  hubUrl = REALTIME_HUB_PATH,
  connectionFactory,
  children,
}) => {
  const [client] = useState(() => new RealtimeClient(hubUrl, connectionFactory));
  const [reconnectCount, setReconnectCount] = useState(0);

  const subscribeConnectionState = useCallback(
    (onStoreChange: () => void) => client.subscribeState(onStoreChange),
    [client],
  );
  const getConnectionState = useCallback(() => client.getState(), [client]);
  const connectionState = useSyncExternalStore(
    subscribeConnectionState,
    getConnectionState,
    getConnectionState,
  );

  useEffect(() => {
    const unsubReconnect = client.subscribeReconnected(() => {
      setReconnectCount((count) => count + 1);
    });
    return () => {
      unsubReconnect();
      client.setSession(false, null);
    };
  }, [client]);

  useEffect(() => {
    client.setSession(enabled, sessionKey);
  }, [client, enabled, sessionKey]);

  const subscribe = useCallback<RealtimeContextValue['subscribe']>(
    (channel, event, handler) =>
      client.subscribe(channel, event, handler as RealtimeEventHandler<unknown>),
    [client],
  );

  const subscribeChannel = useCallback<RealtimeContextValue['subscribeChannel']>(
    (channel, handler) =>
      client.subscribeChannel(channel, handler as RealtimeEventHandler<unknown>),
    [client],
  );

  const value = useMemo<RealtimeContextValue>(
    () => ({
      connectionState,
      isConnected: connectionState === 'connected',
      reconnectCount,
      subscribe,
      subscribeChannel,
    }),
    [connectionState, reconnectCount, subscribe, subscribeChannel],
  );

  return (
    <RealtimeContext.Provider value={value}>
      {children}
    </RealtimeContext.Provider>
  );
};
