import {
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
  type HubConnection,
} from '@microsoft/signalr';
import type {
  RealtimeConnectionState,
  RealtimeEvent,
  RealtimeEventHandler,
} from './types';

export const REALTIME_HUB_PATH = '/hubs/realtime';
export const REALTIME_CLIENT_EVENT = 'realtime:event';

const RECONNECT_DELAYS_MS = [0, 2000, 5000, 10000, 30000];

export type HubConnectionFactory = (hubUrl: string) => HubConnection;

function createDefaultConnection(hubUrl: string): HubConnection {
  return new HubConnectionBuilder()
    .withUrl(hubUrl, { withCredentials: true })
    .withAutomaticReconnect(RECONNECT_DELAYS_MS)
    .configureLogging(import.meta.env.DEV ? LogLevel.Warning : LogLevel.Error)
    .build();
}

export class RealtimeClient {
  private readonly hubUrl: string;
  private readonly connectionFactory: HubConnectionFactory;
  private readonly listeners = new Map<string, Set<RealtimeEventHandler<unknown>>>();
  private readonly stateListeners = new Set<(state: RealtimeConnectionState) => void>();
  private readonly reconnectListeners = new Set<() => void>();

  private connection: HubConnection | null = null;
  private state: RealtimeConnectionState = 'disconnected';
  private desiredEnabled = false;
  private desiredSessionKey: string | number | null = null;
  private activeSessionKey: string | number | null = null;
  private pendingStopTimer: ReturnType<typeof setTimeout> | null = null;
  private opChain: Promise<void> = Promise.resolve();
  private disposed = false;

  constructor(
    hubUrl: string = REALTIME_HUB_PATH,
    connectionFactory: HubConnectionFactory = createDefaultConnection,
  ) {
    this.hubUrl = hubUrl;
    this.connectionFactory = connectionFactory;
  }

  getState(): RealtimeConnectionState {
    return this.state;
  }

  subscribe(
    channel: string,
    event: string,
    handler: RealtimeEventHandler<unknown>,
  ): () => void {
    return this.addListener(`${channel}:${event}`, handler);
  }

  subscribeChannel(
    channel: string,
    handler: RealtimeEventHandler<unknown>,
  ): () => void {
    return this.addListener(`${channel}:*`, handler);
  }

  subscribeState(listener: (state: RealtimeConnectionState) => void): () => void {
    this.stateListeners.add(listener);
    return () => {
      this.stateListeners.delete(listener);
    };
  }

  subscribeReconnected(listener: () => void): () => void {
    this.reconnectListeners.add(listener);
    return () => {
      this.reconnectListeners.delete(listener);
    };
  }

  /**
   * Synchronizes connection lifecycle with authentication/session state.
   * Uses a micro-deferred stop so React StrictMode unmount/remount cycles do not abort negotiation.
   */
  setSession(enabled: boolean, sessionKey: string | number | null = null): void {
    if (this.disposed) return;
    this.desiredEnabled = enabled;
    this.desiredSessionKey = sessionKey;

    if (this.pendingStopTimer !== null) {
      clearTimeout(this.pendingStopTimer);
      this.pendingStopTimer = null;
    }

    if (!enabled) {
      this.pendingStopTimer = setTimeout(() => {
        this.pendingStopTimer = null;
        if (!this.desiredEnabled) {
          this.enqueue(() => this.stopInternal());
        }
      }, 0);
      return;
    }

    this.enqueue(() => this.ensureStartedInternal());
  }

  dispose(): void {
    this.disposed = true;
    this.desiredEnabled = false;
    if (this.pendingStopTimer !== null) {
      clearTimeout(this.pendingStopTimer);
      this.pendingStopTimer = null;
    }
    this.enqueue(() => this.stopInternal());
    this.listeners.clear();
    this.stateListeners.clear();
    this.reconnectListeners.clear();
  }

  private addListener(
    key: string,
    handler: RealtimeEventHandler<unknown>,
  ): () => void {
    let bucket = this.listeners.get(key);
    if (!bucket) {
      bucket = new Set();
      this.listeners.set(key, bucket);
    }
    bucket.add(handler);
    return () => {
      const current = this.listeners.get(key);
      if (!current) return;
      current.delete(handler);
      if (current.size === 0) {
        this.listeners.delete(key);
      }
    };
  }

  private enqueue(op: () => Promise<void>): void {
    this.opChain = this.opChain.then(op, op);
  }

  private setState(next: RealtimeConnectionState): void {
    if (this.state === next) return;
    this.state = next;
    for (const listener of this.stateListeners) {
      listener(next);
    }
  }

  private dispatch(envelope: RealtimeEvent<unknown>): void {
    if (!envelope || typeof envelope.channel !== 'string' || typeof envelope.event !== 'string') {
      return;
    }
    const exact = this.listeners.get(`${envelope.channel}:${envelope.event}`);
    if (exact) {
      for (const handler of [...exact]) {
        handler(envelope);
      }
    }
    const channelWildcard = this.listeners.get(`${envelope.channel}:*`);
    if (channelWildcard) {
      for (const handler of [...channelWildcard]) {
        handler(envelope);
      }
    }
  }

  private async ensureStartedInternal(): Promise<void> {
    if (this.disposed || !this.desiredEnabled) {
      return;
    }

    if (
      this.connection &&
      this.activeSessionKey !== null &&
      this.desiredSessionKey !== this.activeSessionKey
    ) {
      await this.stopInternal();
    }

    if (this.disposed || !this.desiredEnabled) {
      return;
    }

    if (!this.connection) {
      this.connection = this.buildConnection();
    }

    if (this.connection.state === HubConnectionState.Connected) {
      this.setState('connected');
      return;
    }

    if (this.connection.state !== HubConnectionState.Disconnected) {
      return;
    }

    const conn = this.connection;
    const sessionKey = this.desiredSessionKey;
    this.activeSessionKey = sessionKey;
    this.setState('connecting');

    try {
      await conn.start();
      if (
        this.disposed ||
        !this.desiredEnabled ||
        this.desiredSessionKey !== sessionKey ||
        this.connection !== conn
      ) {
        await conn.stop().catch(() => undefined);
        return;
      }
      this.setState('connected');
    } catch (err) {
      if (!this.disposed && this.desiredEnabled && this.connection === conn) {
        console.warn('[realtime] SignalR connection start failed:', err);
      }
      this.setState('disconnected');
    }
  }

  private async stopInternal(): Promise<void> {
    const conn = this.connection;
    this.connection = null;
    this.activeSessionKey = null;
    if (!conn) {
      this.setState('disconnected');
      return;
    }

    try {
      if (conn.state !== HubConnectionState.Disconnected) {
        await conn.stop();
      }
    } finally {
      this.setState('disconnected');
    }
  }

  private buildConnection(): HubConnection {
    const conn = this.connectionFactory(this.hubUrl);
    conn.on(REALTIME_CLIENT_EVENT, (envelope: RealtimeEvent<unknown>) => {
      if (this.connection !== conn) return;
      this.dispatch(envelope);
    });
    conn.onreconnecting(() => {
      if (this.connection !== conn) return;
      this.setState('reconnecting');
    });
    conn.onreconnected(() => {
      if (this.connection !== conn) return;
      this.setState('connected');
      for (const listener of this.reconnectListeners) {
        listener();
      }
    });
    conn.onclose(() => {
      if (this.connection !== conn) return;
      this.setState('disconnected');
    });
    return conn;
  }
}
