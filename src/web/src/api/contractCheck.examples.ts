/**
 * Compile-time OpenAPI contract checks for optional example modules (Expenses & Assets).
 * Included only in the Full edition tsconfig (`tsconfig.json`), excluded from `tsconfig.framework.json`.
 */
import type { components } from './openapi.generated';
import type { Expect, IsAssignable, IsRequestContract, IsResponseContract, Widen } from './contractCheck';
import type { PagedResult } from '@/api/types';
import type { EnqueuedJobResponse as JobEnqueuedResponse } from '@/api/types';
import type {
  CreateExpenseInput,
  ExpenseActionDto,
  ExpenseActionInput,
  ExpenseExportInput,
  ExpenseImportInput,
  ExpenseImportRowInput,
  ExpenseRequestDto,
  UpdateExpenseInput,
} from '@/features/expenses/types';
import type { DashboardSummary } from '@/features/expenses/api/dashboard';
import type {
  AssetDetailDto,
  AssetSummaryDto,
  CreateAssetRequest,
  DeactivateAssetRequest,
  UpdateAssetRequest,
} from '@/features/assets/api';

type Schemas = components['schemas'];

export type _CheckExpenseRequest = Expect<
  IsResponseContract<
    Widen<ExpenseRequestDto, 'currency' | 'status'>,
    Schemas['ExpenseRequestDto']
  >
>;

export type _CheckExpenseAction = Expect<
  IsResponseContract<ExpenseActionDto, Schemas['ExpenseActionDto']>
>;

export type _CheckDashboardSummary = Expect<
  IsResponseContract<DashboardSummary, Schemas['DashboardSummaryDto']>
>;

export type _CheckJobEnqueued = Expect<
  IsResponseContract<JobEnqueuedResponse, Schemas['EnqueuedJobResponse']>
>;

export type _CheckAssetSummary = Expect<
  IsResponseContract<AssetSummaryDto, Schemas['AssetSummaryDto']>
>;

export type _CheckAssetDetail = Expect<
  IsResponseContract<AssetDetailDto, Schemas['AssetDetailDto']>
>;

export type _CheckPagedExpenses = Expect<
  IsResponseContract<
    PagedResult<Widen<ExpenseRequestDto, 'currency' | 'status'>>,
    Schemas['PagedResultOfExpenseRequestDto']
  >
>;

export type _CheckPagedAssets = Expect<
  IsResponseContract<PagedResult<AssetSummaryDto>, Schemas['PagedResultOfAssetSummaryDto']>
>;

export type _CheckCreateExpenseInput = Expect<
  IsAssignable<CreateExpenseInput, Schemas['CreateExpenseRequest']>
>;
export type _CheckUpdateExpenseInput = Expect<
  IsAssignable<UpdateExpenseInput, Schemas['UpdateExpenseRequest']>
>;
export type _CheckExpenseImportRowInput = Expect<
  IsAssignable<ExpenseImportRowInput, Schemas['ExpenseImportRowPayload']>
>;
export type _CheckCreateAssetRequest = Expect<
  IsAssignable<CreateAssetRequest, Schemas['CreateAssetRequest']>
>;
export type _CheckUpdateAssetRequest = Expect<
  IsAssignable<UpdateAssetRequest, Schemas['UpdateAssetRequest']>
>;
export type _CheckDeactivateAssetRequest = Expect<
  IsAssignable<DeactivateAssetRequest, Schemas['DeactivateAssetRequest']>
>;
export type _CheckExpenseActionInput = Expect<
  IsRequestContract<ExpenseActionInput, Schemas['ExpenseActionRequest']>
>;
export type _CheckExpenseExportInput = Expect<
  IsRequestContract<ExpenseExportInput, Schemas['EnqueueExpenseExportRequest']>
>;
export type _CheckExpenseImportInput = Expect<
  IsRequestContract<ExpenseImportInput, Schemas['EnqueueExpenseImportRequest']>
>;
