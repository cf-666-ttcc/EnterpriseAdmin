import React from 'react';
import { act, cleanup, render, screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { DeferredMount } from '@/shared/components/DeferredMount';

describe('DeferredMount', () => {
  afterEach(() => {
    cleanup();
    vi.unstubAllGlobals();
  });

  it('does not mount expensive children until the host nears the viewport', () => {
    let observerCallback: IntersectionObserverCallback | undefined;
    const observe = vi.fn();
    const disconnect = vi.fn();
    class IntersectionObserverMock {
      constructor(callback: IntersectionObserverCallback) {
        observerCallback = callback;
      }
      observe = observe;
      disconnect = disconnect;
      unobserve = vi.fn();
      takeRecords = vi.fn(() => []);
      root = null;
      rootMargin = '0px';
      thresholds = [];
    }

    vi.stubGlobal('IntersectionObserver', IntersectionObserverMock);
    const expensiveChild = vi.fn(() => <span>deferred content</span>);
    render(
      <DeferredMount fallback={<span>placeholder</span>}>
        {React.createElement(expensiveChild)}
      </DeferredMount>,
    );

    expect(screen.getByText('placeholder')).toBeInTheDocument();
    expect(expensiveChild).not.toHaveBeenCalled();
    expect(observe).toHaveBeenCalledTimes(1);

    act(() => {
      observerCallback?.(
        [{ isIntersecting: true } as IntersectionObserverEntry],
        {} as IntersectionObserver,
      );
    });

    expect(screen.getByText('deferred content')).toBeInTheDocument();
    expect(expensiveChild).toHaveBeenCalled();
    expect(disconnect).toHaveBeenCalled();
  });

  it('mounts children when IntersectionObserver is unavailable', () => {
    vi.stubGlobal('IntersectionObserver', undefined);
    render(
      <DeferredMount fallback={<span>placeholder</span>}>
        <span>content</span>
      </DeferredMount>,
    );
    expect(screen.getByText('content')).toBeInTheDocument();
    expect(screen.queryByText('placeholder')).not.toBeInTheDocument();
  });
});
