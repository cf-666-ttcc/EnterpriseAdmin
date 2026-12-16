export interface FilePurposeSpecDto {
  purpose: string;
  label: string;
  maxSizeBytes: number;
  allowedExtensions: string[];
  retentionHours: number;
}

export interface FilePurposesResponseDto {
  fileStorageEnabled: boolean;
  purposes: FilePurposeSpecDto[];
}

export interface FileLinkSummaryDto {
  id: string;
  resourceType: string;
  resourceId: string;
  purpose: string;
  createdAtUtc: string;
}

export interface FileListItemDto {
  id: string;
  originalFileName: string;
  contentType: string;
  sizeBytes: number;
  purpose: string;
  status: string;
  canPreview: boolean;
  canDownload: boolean;
  linkCount: number;
  links: FileLinkSummaryDto[];
  createdAtUtc: string;
  expiresAtUtc?: string | null;
  deletedAtUtc?: string | null;
}

export interface FileStorageStatsDto {
  fileStorageEnabled: boolean;
  activeBytes: number;
  activeCount: number;
  linkedCount: number;
  deletedCount: number;
  expiredCount: number;
  missingCount: number;
  pendingCleanupCount: number;
}

export interface FileListParams {
  page?: number;
  pageSize?: number;
  keyword?: string;
  purpose?: string;
  contentType?: string;
  status?: string;
  minSizeBytes?: number;
  maxSizeBytes?: number;
  fromUtc?: string;
  toUtc?: string;
}
