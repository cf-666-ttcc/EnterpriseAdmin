export type RealtimeConnectionState =
  | 'disconnected'
  | 'connecting'
  | 'connected'
  | 'reconnecting';

export interface RealtimeEvent<TPayload = unknown> {
  channel: string;
  event: string;
  payload: TPayload;
  occurredAtUtc: string;
}

export type RealtimeEventHandler<TPayload = unknown> = (
  event: RealtimeEvent<TPayload>,
) => void;

export interface RealtimeContextValue {
  connectionState: RealtimeConnectionState;
  isConnected: boolean;
  reconnectCount: number;
  subscribe: <TPayload = unknown>(
    channel: string,
    event: string,
    handler: RealtimeEventHandler<TPayload>,
  ) => () => void;
  subscribeChannel: <TPayload = unknown>(
    channel: string,
    handler: RealtimeEventHandler<TPayload>,
  ) => () => void;
}
