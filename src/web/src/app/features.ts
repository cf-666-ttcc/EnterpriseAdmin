import {
  findFeatureRoute as matchFeatureRoute,
  validateFeatureRoutes,
  type Feature,
  type FeatureRoute,
} from './featureRoute';
import { dashboardFeature } from '@/features/dashboard/routes';
import { expensesFeature } from '@/features/expenses/routes';
import { jobsFeature } from '@/features/jobs/routes';
import { notificationsFeature } from '@/features/notifications/routes';
import { organizationFeature } from '@/features/organization/routes';
import { permissionsFeature } from '@/features/permissions/routes';
import { auditFeature } from '@/features/audit/routes';
import { assetsFeature } from '@/features/assets/routes';
import { systemFeature } from '@/features/system/routes';

const features: Feature[] = [
  dashboardFeature,
  expensesFeature,
  jobsFeature,
  notificationsFeature,
  organizationFeature,
  permissionsFeature,
  auditFeature,
  assetsFeature,
  systemFeature,
];

export const featureRoutes: FeatureRoute[] = features.flatMap((feature) => feature.routes);

const routeIssues = validateFeatureRoutes(featureRoutes);
if (routeIssues.length > 0) {
  throw new Error(`Invalid frontend route registry: ${routeIssues.map((i) => i.message).join('; ')}`);
}

export const registeredComponentKeys = new Set(featureRoutes.map((route) => route.componentKey));

export function findFeatureRoute(pathname: string): FeatureRoute | undefined {
  return matchFeatureRoute(featureRoutes, pathname);
}

export const jobLabels = new Map<string, string>();
for (const feature of features) {
  for (const [type, label] of Object.entries(feature.jobLabels ?? {})) {
    if (jobLabels.has(type)) throw new Error(`Duplicate job type: ${type}`);
    jobLabels.set(type, label);
  }
}
