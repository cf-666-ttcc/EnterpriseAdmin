import { createContext } from 'react';
import type { RealtimeContextValue } from './types';

const noopUnsubscribe = () => () => {};

export const RealtimeContext = createContext<RealtimeContextValue>({
  connectionState: 'disconnected',
  isConnected: false,
  reconnectCount: 0,
  subscribe: noopUnsubscribe,
  subscribeChannel: noopUnsubscribe,
});
