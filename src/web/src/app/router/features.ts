import { lazy, type ComponentType, type LazyExoticComponent } from 'react';
import {
  findFeatureRoute as matchFeatureRoute,
  validateFeatureRoutes,
  type DashboardCardSpec,
  type DashboardShortcutSpec,
  type FeatureAgentActionSpec,
  type FeatureAgentSpec,
  type FeatureRoute,
} from './featureRoute';
import { activeFeatures, buildEdition } from '@feature-registry';
import type { AccessibleRouteDto } from '@/api/types';
import { isSafeReturnPath, matchRoutePattern, normalizePath } from '@/shared/utils/navigation';

export { buildEdition };

export const featureRoutes: FeatureRoute[] = activeFeatures.flatMap((feature) => feature.routes);

const routeIssues = validateFeatureRoutes(featureRoutes);
if (routeIssues.length > 0) {
  throw new Error(`Invalid frontend route registry: ${routeIssues.map((i) => i.message).join('; ')}`);
}

export const registeredComponentKeys = new Set(featureRoutes.map((route) => route.componentKey));

export function findFeatureRoute(pathname: string): FeatureRoute | undefined {
  return matchFeatureRoute(featureRoutes, pathname);
}

const prefetchedRouteKeys = new Set<string>();

/**
 * Warms a lazy route chunk once on menu/tab hover or focus to eliminate first-click navigation latency.
 */
export function prefetchFeatureRoute(pathname: string): void {
  const matched = matchFeatureRoute(featureRoutes, pathname);
  if (!matched || prefetchedRouteKeys.has(matched.componentKey)) return;
  prefetchedRouteKeys.add(matched.componentKey);
  void matched.load().catch(() => {
    prefetchedRouteKeys.delete(matched.componentKey);
  });
}

export function isHomeRoute(route: AccessibleRouteDto): boolean {
  return route.isVisible && isSafeReturnPath(route.path) && !route.path.includes(':')
    && findFeatureRoute(route.path)?.path === route.path;
}

export const jobLabels = new Map<string, string>();
for (const feature of activeFeatures) {
  for (const [type, label] of Object.entries(feature.jobLabels ?? {})) {
    if (jobLabels.has(type)) throw new Error(`Duplicate job type: ${type}`);
    jobLabels.set(type, label);
  }
}

export const dashboardWidgets: LazyExoticComponent<ComponentType>[] = activeFeatures
  .filter((feature): feature is typeof feature & { dashboardWidget: NonNullable<typeof feature.dashboardWidget> } =>
    typeof feature.dashboardWidget === 'function',
  )
  .map((feature) => lazy(feature.dashboardWidget));

export interface RegisteredDashboardCard extends Omit<DashboardCardSpec, 'load'> {
  Component: LazyExoticComponent<ComponentType>;
}

const cardKeys = new Set<string>();
export const dashboardCards: RegisteredDashboardCard[] = activeFeatures
  .flatMap((feature) => feature.dashboardCards ?? [])
  .sort((a, b) => a.defaultOrder - b.defaultOrder)
  .map((spec) => {
    if (cardKeys.has(spec.key)) {
      throw new Error(`Duplicate dashboard card key: ${spec.key}`);
    }
    cardKeys.add(spec.key);
    const { load, ...rest } = spec;
    return {
      ...rest,
      Component: lazy(load),
    };
  });

export const dashboardShortcuts: DashboardShortcutSpec[] = activeFeatures.flatMap(
  (feature) => feature.dashboardShortcuts ?? [],
);

export const featureAgentSpecs: FeatureAgentSpec[] = activeFeatures
  .map((feature) => feature.agent)
  .filter((spec): spec is FeatureAgentSpec => Boolean(spec));

export function getRouteAgentActions(pathname: string): Array<FeatureAgentActionSpec & { moduleKey: string }> {
  const normPath = normalizePath(pathname);
  const actions: Array<FeatureAgentActionSpec & { moduleKey: string }> = [];
  for (const spec of featureAgentSpecs) {
    for (const action of spec.quickActions ?? []) {
      if (
        normalizePath(action.routePattern) === normPath
        || matchRoutePattern(action.routePattern, normPath)
      ) {
        actions.push({ ...action, moduleKey: spec.moduleKey });
      }
    }
  }
  return actions;
}
