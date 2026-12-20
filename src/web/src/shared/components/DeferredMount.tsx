import React, { useEffect, useRef, useState } from 'react';

export interface DeferredMountProps {
  children: React.ReactNode;
  fallback: React.ReactNode;
  /** Start loading shortly before the content reaches the viewport. */
  rootMargin?: string;
}

/** Mounts expensive content only when it is close to the viewport. */
export const DeferredMount: React.FC<DeferredMountProps> = ({
  children,
  fallback,
  rootMargin = '240px 0px',
}) => {
  const hostRef = useRef<HTMLDivElement | null>(null);
  const [isNearViewport, setIsNearViewport] = useState(
    () => typeof IntersectionObserver === 'undefined',
  );

  useEffect(() => {
    if (isNearViewport) return;
    const host = hostRef.current;
    if (!host) return;

    const observer = new IntersectionObserver(
      (entries) => {
        if (entries.some((entry) => entry.isIntersecting)) {
          setIsNearViewport(true);
          observer.disconnect();
        }
      },
      { rootMargin },
    );
    observer.observe(host);
    return () => observer.disconnect();
  }, [isNearViewport, rootMargin]);

  return <div ref={hostRef}>{isNearViewport ? children : fallback}</div>;
};
