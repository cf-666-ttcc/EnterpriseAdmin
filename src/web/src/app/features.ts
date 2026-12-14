import type { Feature } from './featureRoute';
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

export const featureRoutes = features.flatMap((feature) => feature.routes);
export const jobLabels = new Map<string, string>();
for (const feature of features) {
  for (const [type, label] of Object.entries(feature.jobLabels ?? {})) {
    if (jobLabels.has(type)) throw new Error(`Duplicate job type: ${type}`);
    jobLabels.set(type, label);
  }
}
