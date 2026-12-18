import type { Feature } from './featureRoute';
import { activeFeatures as coreFeatures } from './features.core';
import { expensesFeature } from '@/features/expenses/routes';
import { assetsFeature } from '@/features/assets/routes';

export const buildEdition: 'framework' | 'full' = 'full';

export const activeFeatures: Feature[] = [
  ...coreFeatures,
  expensesFeature,
  assetsFeature,
];
