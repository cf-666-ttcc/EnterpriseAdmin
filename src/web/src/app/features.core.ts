import type { Feature } from './featureRoute';
import { dashboardFeature } from '@/features/dashboard/routes';
import { profileFeature } from '@/features/profile/routes';
import { jobsFeature } from '@/features/jobs/routes';
import { filesFeature } from '@/features/files/routes';
import { notificationsFeature } from '@/features/notifications/routes';
import { organizationFeature } from '@/features/organization/routes';
import { permissionsFeature } from '@/features/permissions/routes';
import { auditFeature } from '@/features/audit/routes';
import { systemFeature } from '@/features/system/routes';
import { schedulesFeature } from '@/features/schedules/routes';
import { modulesFeature } from '@/features/modules/routes';

export const buildEdition: 'framework' | 'full' = 'framework';

export const activeFeatures: Feature[] = [
  dashboardFeature,
  profileFeature,
  jobsFeature,
  filesFeature,
  notificationsFeature,
  organizationFeature,
  permissionsFeature,
  auditFeature,
  systemFeature,
  schedulesFeature,
  modulesFeature,
];
