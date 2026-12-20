import { openapiClient, unwrapOpenApi } from './openapiClient';
import type { DepartmentNodeDto, PagedResult, UserListParams, UserSummaryDto } from './types';

/** Read-only organization lookups consumed by multiple features. */
export const organizationDirectoryApi = {
  getDepartmentTree: (signal?: AbortSignal) =>
    unwrapOpenApi<DepartmentNodeDto[]>(
      openapiClient.GET('/api/v1/departments/tree', { signal }),
      'GET',
    ),

  listUsers: (params: UserListParams, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<UserSummaryDto>>(
      openapiClient.GET('/api/v1/users', {
        params: {
          query: {
            page: params.page ?? 1,
            pageSize: params.pageSize ?? 20,
            keyword: params.keyword,
            departmentId: params.departmentId,
            positionId: params.positionId,
            isActive: params.isActive,
            isLockedOut: params.isLockedOut,
          },
        },
        signal,
      }),
      'GET',
    ),
};
