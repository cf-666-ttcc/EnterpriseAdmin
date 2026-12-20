import React, { useEffect, useRef } from 'react';

interface LoginDotGridBackgroundProps {
  primaryColor?: string;
}

interface RgbColor {
  r: number;
  g: number;
  b: number;
}

interface DotNode {
  bx: number;
  by: number;
  ox: number;
  oy: number;
  vx: number;
  vy: number;
  emphasis: number;
}

interface Shockwave {
  x: number;
  y: number;
  startTime: number;
  maxRadius: number;
}

const DEFAULT_PRIMARY_RGB: RgbColor = { r: 22, g: 119, b: 255 };
const BASE_DOT_RGB: RgbColor = { r: 148, g: 163, b: 184 };

const GRID_GAP = 26;
const BASE_RADIUS = 1.45;
const POINTER_RADIUS = 155;
const POINTER_PUSH = 15;
const SPRING_STIFFNESS = 0.085;
const SPRING_DAMPING = 0.78;
const WAVE_SPEED = 360;
const WAVE_BAND = 76;
const MAX_SHOCKWAVES = 4;

function parseHexColor(raw: string | undefined): RgbColor | null {
  if (!raw) return null;
  const trimmed = raw.trim();
  const shortMatch = /^#([0-9a-fA-F]{3})$/.exec(trimmed);
  const shortHex = shortMatch?.[1];
  if (shortHex) {
    const r = parseInt(shortHex.charAt(0) + shortHex.charAt(0), 16);
    const g = parseInt(shortHex.charAt(1) + shortHex.charAt(1), 16);
    const b = parseInt(shortHex.charAt(2) + shortHex.charAt(2), 16);
    return { r, g, b };
  }
  const fullMatch = /^#([0-9a-fA-F]{6})$/.exec(trimmed);
  const hex = fullMatch?.[1];
  if (hex) {
    return {
      r: parseInt(hex.slice(0, 2), 16),
      g: parseInt(hex.slice(2, 4), 16),
      b: parseInt(hex.slice(4, 6), 16),
    };
  }
  return null;
}

function resolvePrimaryRgb(fallbackColor?: string): RgbColor {
  if (typeof document !== 'undefined' && typeof getComputedStyle === 'function') {
    const cssVar = getComputedStyle(document.documentElement).getPropertyValue('--app-primary');
    const parsedVar = parseHexColor(cssVar);
    if (parsedVar) return parsedVar;
  }
  return parseHexColor(fallbackColor) ?? DEFAULT_PRIMARY_RGB;
}

function buildDots(width: number, height: number): DotNode[] {
  const cols = Math.ceil(width / GRID_GAP) + 1;
  const rows = Math.ceil(height / GRID_GAP) + 1;
  const offsetX = (width - (cols - 1) * GRID_GAP) * 0.5;
  const offsetY = (height - (rows - 1) * GRID_GAP) * 0.5;
  const dots: DotNode[] = [];

  for (let row = 0; row < rows; row++) {
    const by = offsetY + row * GRID_GAP;
    for (let col = 0; col < cols; col++) {
      const bx = offsetX + col * GRID_GAP;
      dots.push({
        bx,
        by,
        ox: 0,
        oy: 0,
        vx: 0,
        vy: 0,
        emphasis: 0,
      });
    }
  }
  return dots;
}

function getCanvas2DContext(canvas: HTMLCanvasElement): CanvasRenderingContext2D | null {
  try {
    return canvas.getContext('2d');
  } catch {
    return null;
  }
}

export const LoginDotGridBackground: React.FC<LoginDotGridBackgroundProps> = ({ primaryColor }) => {
  const canvasRef = useRef<HTMLCanvasElement | null>(null);
  const primaryRgbRef = useRef<RgbColor>(resolvePrimaryRgb(primaryColor));

  useEffect(() => {
    primaryRgbRef.current = resolvePrimaryRgb(primaryColor);
    if (typeof document === 'undefined' || typeof MutationObserver === 'undefined') return;
    const observer = new MutationObserver(() => {
      primaryRgbRef.current = resolvePrimaryRgb(primaryColor);
    });
    observer.observe(document.documentElement, {
      attributes: true,
      attributeFilter: ['style'],
    });
    return () => observer.disconnect();
  }, [primaryColor]);

  useEffect(() => {
    const canvas = canvasRef.current;
    if (!canvas || typeof window === 'undefined') return;

    const context = getCanvas2DContext(canvas);
    if (!context) return;

    const motionQuery =
      typeof window.matchMedia === 'function'
        ? window.matchMedia('(prefers-reduced-motion: reduce)')
        : null;
    let reducedMotion = motionQuery?.matches ?? false;

    let width = 0;
    let height = 0;
    let dpr = 1;
    let dots: DotNode[] = [];
    let rafId: number | null = null;
    let lastFrameTime = performance.now();

    const pointer = {
      x: -9999,
      y: -9999,
      active: false,
      smoothX: -9999,
      smoothY: -9999,
    };

    const shockwaves: Shockwave[] = [];

    const resize = () => {
      const rect = canvas.getBoundingClientRect();
      width = Math.max(1, Math.round(rect.width || window.innerWidth));
      height = Math.max(1, Math.round(rect.height || window.innerHeight));
      dpr = Math.min(window.devicePixelRatio || 1, 2);
      canvas.width = Math.round(width * dpr);
      canvas.height = Math.round(height * dpr);
      dots = buildDots(width, height);
    };

    const renderFrame = (now: number, staticOnly: boolean) => {
      const dt = staticOnly ? 0 : Math.min((now - lastFrameTime) / 16.667, 2.2);
      lastFrameTime = now;
      const t = staticOnly ? 0 : now * 0.001;
      const primary = primaryRgbRef.current;

      context.setTransform(dpr, 0, 0, dpr, 0, 0);
      context.clearRect(0, 0, width, height);

      if (pointer.active && !staticOnly) {
        if (pointer.smoothX < -1000) {
          pointer.smoothX = pointer.x;
          pointer.smoothY = pointer.y;
        } else {
          const lerpFactor = 1 - Math.pow(0.76, dt);
          pointer.smoothX += (pointer.x - pointer.smoothX) * lerpFactor;
          pointer.smoothY += (pointer.y - pointer.smoothY) * lerpFactor;
        }

        // Subtle pointer aura following cursor
        const aura = context.createRadialGradient(
          pointer.smoothX,
          pointer.smoothY,
          0,
          pointer.smoothX,
          pointer.smoothY,
          210,
        );
        aura.addColorStop(0, `rgba(${primary.r}, ${primary.g}, ${primary.b}, 0.11)`);
        aura.addColorStop(0.55, `rgba(${primary.r}, ${primary.g}, ${primary.b}, 0.035)`);
        aura.addColorStop(1, `rgba(${primary.r}, ${primary.g}, ${primary.b}, 0)`);
        context.fillStyle = aura;
        context.fillRect(0, 0, width, height);
      }

      // Prune completed shockwaves
      for (let i = shockwaves.length - 1; i >= 0; i--) {
        const wave = shockwaves[i];
        if (!wave) continue;
        const radius = ((now - wave.startTime) * 0.001) * WAVE_SPEED;
        if (radius > wave.maxRadius + WAVE_BAND) {
          shockwaves.splice(i, 1);
        }
      }

      const dampingFactor = staticOnly ? 0 : Math.pow(SPRING_DAMPING, dt);
      const pointerRadiusSq = POINTER_RADIUS * POINTER_RADIUS;
      const cx = width * 0.5;
      const cy = height * 0.5;
      const maxEdgeDist = Math.hypot(cx, cy) || 1;

      for (const dot of dots) {
        // Dual-frequency ambient wave for organic fluid motion
        const wave1 = Math.sin(dot.bx * 0.011 + dot.by * 0.007 - t * 1.15);
        const wave2 = Math.cos(dot.bx * 0.007 - dot.by * 0.012 + t * 0.85);
        const ambientWave = wave1 * 0.6 + wave2 * 0.4; // [-1, 1]
        const waveNorm = (ambientWave + 1) * 0.5; // [0, 1]

        let targetOx = wave2 * 2.2;
        let targetOy = wave1 * 2.6;
        let targetEmphasis = waveNorm * 0.18;

        // Pointer proximity field
        if (pointer.active && !staticOnly) {
          const dx = dot.bx - pointer.smoothX;
          const dy = dot.by - pointer.smoothY;
          const distSq = dx * dx + dy * dy;
          if (distSq < pointerRadiusSq && distSq > 0.001) {
            const dist = Math.sqrt(distSq);
            const falloff = 1 - dist / POINTER_RADIUS;
            const curve = falloff * falloff;
            const push = curve * POINTER_PUSH;
            targetOx += (dx / dist) * push;
            targetOy += (dy / dist) * push;
            targetEmphasis = Math.max(targetEmphasis, curve * 0.96);
          }
        }

        // Click shockwaves
        if (!staticOnly && shockwaves.length > 0) {
          for (const wave of shockwaves) {
            const waveRadius = ((now - wave.startTime) * 0.001) * WAVE_SPEED;
            const dx = dot.bx - wave.x;
            const dy = dot.by - wave.y;
            const dist = Math.hypot(dx, dy);
            const bandDelta = Math.abs(dist - waveRadius);
            if (bandDelta < WAVE_BAND && dist > 0.001) {
              const progress = Math.min(1, waveRadius / wave.maxRadius);
              const envelope = Math.cos((bandDelta / WAVE_BAND) * Math.PI * 0.5) * (1 - progress);
              const impulse = envelope * 14;
              targetOx += (dx / dist) * impulse;
              targetOy += (dy / dist) * impulse;
              targetEmphasis = Math.max(targetEmphasis, envelope * 0.92);
            }
          }
        }

        if (staticOnly) {
          dot.ox = targetOx;
          dot.oy = targetOy;
          dot.emphasis = targetEmphasis;
        } else {
          dot.vx = (dot.vx + (targetOx - dot.ox) * SPRING_STIFFNESS * dt) * dampingFactor;
          dot.vy = (dot.vy + (targetOy - dot.oy) * SPRING_STIFFNESS * dt) * dampingFactor;
          dot.ox += dot.vx * dt;
          dot.oy += dot.vy * dt;
          dot.emphasis += (targetEmphasis - dot.emphasis) * (1 - Math.pow(0.82, dt));
        }

        const x = dot.bx + dot.ox;
        const y = dot.by + dot.oy;

        // Soft edge vignette so the grid breathes smoothly at viewport boundaries
        const edgeRatio = Math.hypot(dot.bx - cx, dot.by - cy) / maxEdgeDist;
        const edgeFade = Math.max(0.28, 1 - edgeRatio * edgeRatio * 0.62);

        const emphasis = Math.min(1, Math.max(0, dot.emphasis));
        const radius = BASE_RADIUS + waveNorm * 0.55 + emphasis * 2.15;
        const r = Math.round(BASE_DOT_RGB.r + (primary.r - BASE_DOT_RGB.r) * emphasis);
        const g = Math.round(BASE_DOT_RGB.g + (primary.g - BASE_DOT_RGB.g) * emphasis);
        const b = Math.round(BASE_DOT_RGB.b + (primary.b - BASE_DOT_RGB.b) * emphasis);
        const alpha = (0.28 + waveNorm * 0.16 + emphasis * 0.52) * edgeFade;

        if (emphasis > 0.36) {
          context.beginPath();
          context.arc(x, y, radius * 2.35, 0, Math.PI * 2);
          context.fillStyle = `rgba(${primary.r}, ${primary.g}, ${primary.b}, ${(emphasis - 0.36) * 0.24 * edgeFade})`;
          context.fill();
        }

        context.beginPath();
        context.arc(x, y, radius, 0, Math.PI * 2);
        context.fillStyle = `rgba(${r}, ${g}, ${b}, ${alpha})`;
        context.fill();
      }
    };

    const tick = (now: number) => {
      renderFrame(now, false);
      rafId = window.requestAnimationFrame(tick);
    };

    const startLoop = () => {
      if (reducedMotion || document.visibilityState === 'hidden') {
        renderFrame(performance.now(), true);
        return;
      }
      if (rafId !== null) return;
      lastFrameTime = performance.now();
      rafId = window.requestAnimationFrame(tick);
    };

    const stopLoop = () => {
      if (rafId !== null) {
        window.cancelAnimationFrame(rafId);
        rafId = null;
      }
    };

    const handlePointerMove = (event: PointerEvent) => {
      const rect = canvas.getBoundingClientRect();
      pointer.x = event.clientX - rect.left;
      pointer.y = event.clientY - rect.top;
      pointer.active = true;
    };

    const handlePointerLeave = () => {
      pointer.active = false;
    };

    const handlePointerDown = (event: PointerEvent) => {
      if (reducedMotion) return;
      const target = event.target as HTMLElement | null;
      if (target && target.closest('input, textarea, button, a, label')) {
        return;
      }
      const rect = canvas.getBoundingClientRect();
      const x = event.clientX - rect.left;
      const y = event.clientY - rect.top;
      if (shockwaves.length >= MAX_SHOCKWAVES) {
        shockwaves.shift();
      }
      shockwaves.push({
        x,
        y,
        startTime: performance.now(),
        maxRadius: Math.min(460, Math.max(260, Math.hypot(width, height) * 0.34)),
      });
    };

    const handleVisibilityChange = () => {
      if (document.visibilityState === 'hidden') {
        stopLoop();
      } else {
        startLoop();
      }
    };

    const handleMotionChange = (event: MediaQueryListEvent) => {
      reducedMotion = event.matches;
      stopLoop();
      startLoop();
    };

    resize();
    startLoop();

    const resizeObserver =
      typeof ResizeObserver !== 'undefined'
        ? new ResizeObserver(() => {
            resize();
            if (reducedMotion) {
              renderFrame(performance.now(), true);
            }
          })
        : null;
    resizeObserver?.observe(canvas);

    window.addEventListener('pointermove', handlePointerMove, { passive: true });
    window.addEventListener('pointerleave', handlePointerLeave);
    window.addEventListener('blur', handlePointerLeave);
    window.addEventListener('pointerdown', handlePointerDown, { passive: true });
    document.addEventListener('visibilitychange', handleVisibilityChange);
    motionQuery?.addEventListener('change', handleMotionChange);

    return () => {
      stopLoop();
      resizeObserver?.disconnect();
      window.removeEventListener('pointermove', handlePointerMove);
      window.removeEventListener('pointerleave', handlePointerLeave);
      window.removeEventListener('blur', handlePointerLeave);
      window.removeEventListener('pointerdown', handlePointerDown);
      document.removeEventListener('visibilitychange', handleVisibilityChange);
      motionQuery?.removeEventListener('change', handleMotionChange);
    };
  }, []);

  return <canvas ref={canvasRef} className="login-dot-canvas" aria-hidden="true" />;
};
