import React from 'react';
import { act, render, renderHook, screen } from '@testing-library/react';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { MemoryRouter } from 'react-router-dom';
import { App as AntdApp } from 'antd';
import { HubConnectionState, type HubConnection } from '@microsoft/signalr';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import {
  RealtimeClient,
  RealtimeContext,
  RealtimeProvider,
  useRealtimeEvent,
  useRealtimeQueryInvalidation,
  useRealtimeStatus,
  type RealtimeContextValue,
  type RealtimeEvent,
} from '@/shared/realtime';
import { useNotificationsRealtime } from '@/features/notifications/hooks/useNotificationsRealtime';
import { announcementsKeys, notificationsKeys } from '@/features/notifications/api/queryKeys';
import { I18nProvider } from '@/shared/i18n';

function createMockHubConnection() {
  let state = HubConnectionState.Disconnected;
  const eventHandlers = new Map<string, Array<(...args: unknown[]) => void>>();
  const reconnectingHandlers: Array<() => void> = [];
  const reconnectedHandlers: Array<() => void> = [];
  const closeHandlers: Array<() => void> = [];

  const conn = {
    get state() {
      return state;
    },
    start: vi.fn(async () => {
      state = HubConnectionState.Connected;
    }),
    stop: vi.fn(async () => {
      state = HubConnectionState.Disconnected;
    }),
    on: vi.fn((method: string, handler: (...args: unknown[]) => void) => {
      const list = eventHandlers.get(method) ?? [];
      list.push(handler);
      eventHandlers.set(method, list);
    }),
    onreconnecting: vi.fn((handler: () => void) => {
      reconnectingHandlers.push(handler);
    }),
    onreconnected: vi.fn((handler: () => void) => {
      reconnectedHandlers.push(handler);
    }),
    onclose: vi.fn((handler: () => void) => {
      closeHandlers.push(handler);
    }),
  };

  return {
    conn: conn as unknown as HubConnection,
    spies: conn,
    emit(method: string, payload: unknown) {
      for (const h of eventHandlers.get(method) ?? []) h(payload);
    },
    triggerReconnecting() {
      state = HubConnectionState.Reconnecting;
      for (const h of reconnectingHandlers) h();
    },
    triggerReconnected() {
      state = HubConnectionState.Connected;
      for (const h of reconnectedHandlers) h();
    },
  };
}

describe('shared/realtime', () => {
  beforeEach(() => {
    vi.useFakeTimers();
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('dispatches channel and exact events and handles StrictMode mount-unmount-remount without stopping', async () => {
    const mock = createMockHubConnection();
    const factory = vi.fn(() => mock.conn);
    const client = new RealtimeClient('/hubs/realtime', factory);

    const exactHandler = vi.fn();
    const channelHandler = vi.fn();
    const unsubExact = client.subscribe('notifications', 'received', exactHandler);
    client.subscribeChannel('notifications', channelHandler);

    // Simulate React StrictMode synchronous enable -> disable -> enable
    client.setSession(true, 'u1:0');
    client.setSession(false, 'u1:0');
    client.setSession(true, 'u1:0');
    await vi.runAllTimersAsync();

    expect(factory).toHaveBeenCalledTimes(1);
    expect(mock.spies.start).toHaveBeenCalledTimes(1);
    expect(mock.spies.stop).not.toHaveBeenCalled();
    expect(client.getState()).toBe('connected');

    const envelope: RealtimeEvent = {
      channel: 'notifications',
      event: 'received',
      payload: { title: 'Notice' },
      occurredAtUtc: '2026-12-18T00:00:00Z',
    };
    mock.emit('realtime:event', envelope);

    expect(exactHandler).toHaveBeenCalledWith(envelope);
    expect(channelHandler).toHaveBeenCalledWith(envelope);

    unsubExact();
    mock.emit('realtime:event', envelope);
    expect(exactHandler).toHaveBeenCalledTimes(1);
    expect(channelHandler).toHaveBeenCalledTimes(2);

    // Switching session stops old connection and starts new one
    const mock2 = createMockHubConnection();
    factory.mockReturnValueOnce(mock2.conn);
    client.setSession(true, 'u2:1');
    await vi.runAllTimersAsync();
    expect(mock.spies.stop).toHaveBeenCalledTimes(1);
    expect(mock2.spies.start).toHaveBeenCalledTimes(1);

    client.dispose();
    await vi.runAllTimersAsync();
  });

  it('invalidates matching query keys on realtime events and reconnect', async () => {
    const queryClient = new QueryClient();
    const invalidateSpy = vi.spyOn(queryClient, 'invalidateQueries').mockResolvedValue();

    const listeners = new Map<string, Set<(e: RealtimeEvent) => void>>();
    let currentValue: RealtimeContextValue = {
      connectionState: 'connected',
      isConnected: true,
      reconnectCount: 0,
      subscribe: (channel, event, handler) => {
        const key = `${channel}:${event}`;
        const set = listeners.get(key) ?? new Set();
        set.add(handler as (e: RealtimeEvent) => void);
        listeners.set(key, set);
        return () => set.delete(handler as (e: RealtimeEvent) => void);
      },
      subscribeChannel: (channel, handler) => {
        const key = `${channel}:*`;
        const set = listeners.get(key) ?? new Set();
        set.add(handler as (e: RealtimeEvent) => void);
        listeners.set(key, set);
        return () => set.delete(handler as (e: RealtimeEvent) => void);
      },
    };

    const Wrapper: React.FC<{ children: React.ReactNode; value: RealtimeContextValue }> = ({
      children,
      value,
    }) => (
      <QueryClientProvider client={queryClient}>
        <RealtimeContext.Provider value={value}>{children}</RealtimeContext.Provider>
      </QueryClientProvider>
    );

    const { rerender } = renderHook(
      () => {
        useRealtimeQueryInvalidation('notifications', ['received'], [notificationsKeys.all]);
        return useRealtimeStatus();
      },
      {
        wrapper: ({ children }) => <Wrapper value={currentValue}>{children}</Wrapper>,
      },
    );

    act(() => {
      for (const fn of listeners.get('notifications:*') ?? []) {
        fn({
          channel: 'notifications',
          event: 'received',
          payload: {},
          occurredAtUtc: '2026-12-18T00:00:00Z',
        });
      }
    });
    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: notificationsKeys.all });

    // Non-matching event is ignored
    invalidateSpy.mockClear();
    act(() => {
      for (const fn of listeners.get('notifications:*') ?? []) {
        fn({
          channel: 'notifications',
          event: 'other',
          payload: {},
          occurredAtUtc: '2026-12-18T00:00:00Z',
        });
      }
    });
    expect(invalidateSpy).not.toHaveBeenCalled();

    // Reconnect reconciles missed events
    currentValue = { ...currentValue, reconnectCount: 1 };
    rerender();
    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: notificationsKeys.all });
  });

  it('RealtimeProvider defaults safely to disconnected when disabled', () => {
    const { result } = renderHook(() => useRealtimeStatus(), {
      wrapper: ({ children }) => <RealtimeProvider enabled={false}>{children}</RealtimeProvider>,
    });
    expect(result.current.isConnected).toBe(false);
    expect(result.current.connectionState).toBe('disconnected');
  });

  it('RealtimeProvider connects and delivers events under React.StrictMode', async () => {
    const mock = createMockHubConnection();
    const factory = vi.fn(() => mock.conn);

    const Listener: React.FC = () => {
      const { isConnected } = useRealtimeStatus();
      const [title, setTitle] = React.useState('none');
      useRealtimeEvent<{ title: string }>('notifications', 'received', (e) => {
        setTitle(e.payload.title);
      });
      return (
        <div>
          <span>{isConnected ? 'connected' : 'offline'}</span>
          <span>{title}</span>
        </div>
      );
    };

    render(
      <React.StrictMode>
        <RealtimeProvider enabled sessionKey="u1:0" connectionFactory={factory}>
          <Listener />
        </RealtimeProvider>
      </React.StrictMode>,
    );

    await act(async () => {
      await vi.runAllTimersAsync();
    });

    expect(factory).toHaveBeenCalledTimes(1);
    expect(mock.spies.start).toHaveBeenCalledTimes(1);
    expect(mock.spies.stop).not.toHaveBeenCalled();
    expect(screen.getByText('connected')).toBeInTheDocument();

    act(() => {
      mock.emit('realtime:event', {
        channel: 'notifications',
        event: 'received',
        payload: { title: '实时公告' },
        occurredAtUtc: '2026-12-18T00:00:00Z',
      });
    });

    expect(screen.getByText('实时公告')).toBeInTheDocument();
  });

  it('useNotificationsRealtime shows toast alert and invalidates caches on received notification', async () => {
    vi.useRealTimers();
    const queryClient = new QueryClient();
    const invalidateSpy = vi.spyOn(queryClient, 'invalidateQueries').mockResolvedValue();

    const listeners = new Map<string, Set<(e: RealtimeEvent) => void>>();
    const ctxValue: RealtimeContextValue = {
      connectionState: 'connected',
      isConnected: true,
      reconnectCount: 0,
      subscribe: (channel, event, handler) => {
        const key = `${channel}:${event}`;
        const set = listeners.get(key) ?? new Set();
        set.add(handler as (e: RealtimeEvent) => void);
        listeners.set(key, set);
        return () => set.delete(handler as (e: RealtimeEvent) => void);
      },
      subscribeChannel: (channel, handler) => {
        const key = `${channel}:*`;
        const set = listeners.get(key) ?? new Set();
        set.add(handler as (e: RealtimeEvent) => void);
        listeners.set(key, set);
        return () => set.delete(handler as (e: RealtimeEvent) => void);
      },
    };

    const TestHarness: React.FC = () => {
      useNotificationsRealtime({ enabled: true, inAppAlertsEnabled: true });
      return <div>ready</div>;
    };

    render(
      <I18nProvider locale="zh-CN">
        <AntdApp>
          <MemoryRouter>
            <QueryClientProvider client={queryClient}>
              <RealtimeContext.Provider value={ctxValue}>
                <TestHarness />
              </RealtimeContext.Provider>
            </QueryClientProvider>
          </MemoryRouter>
        </AntdApp>
      </I18nProvider>,
    );

    act(() => {
      const receivedEvent: RealtimeEvent = {
        channel: 'notifications',
        event: 'received',
        payload: {
          notificationId: 'n-1',
          title: '系统升级公告',
          messageKey: null,
          messageParams: {},
          linkUrl: '/notifications?announcement=a-1',
          createdAtUtc: '2026-12-18T00:00:00Z',
        },
        occurredAtUtc: '2026-12-18T00:00:00Z',
      };
      for (const fn of listeners.get('notifications:*') ?? []) fn(receivedEvent);
      for (const fn of listeners.get('notifications:received') ?? []) fn(receivedEvent);
    });

    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: notificationsKeys.all });
    expect(await screen.findByText('系统升级公告')).toBeInTheDocument();
    expect(screen.getByText('收到新通知')).toBeInTheDocument();

    act(() => {
      const withdrawnEvent: RealtimeEvent = {
        channel: 'notifications',
        event: 'withdrawn',
        payload: { announcementId: 'a-1' },
        occurredAtUtc: '2026-12-18T00:01:00Z',
      };
      for (const fn of listeners.get('notifications:*') ?? []) fn(withdrawnEvent);
    });
    expect(invalidateSpy).toHaveBeenCalledWith({ queryKey: announcementsKeys.all });
  });
});
