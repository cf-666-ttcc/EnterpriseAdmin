import type { Feature } from './featureRoute';
import { dashboardFeature } from '@/features/dashboard/routes';
import { profileFeature } from '@/features/profile/routes';
import { jobsFeature } from '@/features/jobs/routes';
import { filesFeature } from '@/features/files/routes';
import { notificationsFeature } from '@/features/notifications/routes';
import { organizationFeature } from '@/features/organization/routes';
import { permissionsFeature } from '@/features/permissions/routes';
import { loggingFeature } from '@/features/logging/routes';
import { systemFeature } from '@/features/system/routes';
import { modulesFeature } from '@/features/modules/routes';
import { cacheFeature } from '@/features/cache/routes';
import { monitoringFeature } from '@/features/monitoring/routes';
import { agentsFeature } from '@/features/agents/routes';

export const buildEdition: 'framework' | 'full' = 'framework';

export const activeFeatures: Feature[] = [
  dashboardFeature,
  profileFeature,
  jobsFeature,
  filesFeature,
  notificationsFeature,
  organizationFeature,
  permissionsFeature,
  loggingFeature,
  systemFeature,
  modulesFeature,
  cacheFeature,
  monitoringFeature,
  agentsFeature,
];
