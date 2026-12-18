/**
 * Deterministic frontend React + TypeScript + F05 + i18n template renderer (template v1.0.0).
 *
 * Conventions enforced:
 * - Reuses F05 shared components: SearchForm, AdminTable, EditDrawer, DetailDrawer, DepartmentTreeSelect.
 * - Reuses F01/F08 display formatting (useDisplayFormat), i18n (useI18n, registerFeatureMessages,
 *   registerBuiltInMenuLabels), and ProblemDetails form error binding (applyApiFormError).
 * - Uses openapiClient + unwrapOpenApi (no raw fetch, no hardcoded credentials).
 * - Zero hardcoded UI text in TSX; 100% zh-CN / en-US key and placeholder parity.
 * - Status tags always include icon + text (never color-only).
 * - Conditional imports avoid unused-var warnings under ESLint --max-warnings=0.
 */

function escapeTsString(value) {
  return String(value)
    .replaceAll('\\', '\\\\')
    .replaceAll("'", "\\'")
    .replaceAll('\r', '\\r')
    .replaceAll('\n', '\\n');
}

function tsFieldType(field) {
  return field.required ? field.typeSpec.tsType : `${field.typeSpec.tsType} | null`;
}

function tsFormFieldType(field) {
  if (field.type === 'date' || field.type === 'datetime') {
    return field.required ? 'Dayjs' : 'Dayjs | undefined';
  }
  if (field.type === 'bool') {
    return 'boolean';
  }
  if (field.type === 'int') {
    return field.required ? 'number' : 'number | undefined';
  }
  return field.required ? 'string' : 'string | undefined';
}

function renderTypesFile(spec) {
  const { entity, fields } = spec;
  const listFields = fields.filter((f) => f.showInList);
  const editableFields = fields.filter((f) => f.editable);

  const summaryProps = [
    '  id: string;',
    ...listFields.map((f) => `  ${f.name}: ${tsFieldType(f)};`),
    '  departmentId: string;',
    '  departmentName: string;',
    '  ownerUserId: string;',
    '  isActive: boolean;',
    '  rowVersion: string;',
    '  updatedAtUtc: string;',
  ];

  const detailProps = [
    '  id: string;',
    ...fields.map((f) => `  ${f.name}: ${tsFieldType(f)};`),
    '  departmentId: string;',
    '  departmentName: string;',
    '  ownerUserId: string;',
    '  isActive: boolean;',
    '  rowVersion: string;',
    '  createdAtUtc: string;',
    '  updatedAtUtc: string;',
  ];

  const createProps = [
    ...fields.map((f) =>
      f.required
        ? `  ${f.name}: ${f.typeSpec.tsType};`
        : `  ${f.name}?: ${f.typeSpec.tsType} | null;`,
    ),
    '  departmentId?: string | null;',
  ];

  const updateProps = [
    ...editableFields.map((f) =>
      f.required
        ? `  ${f.name}: ${f.typeSpec.tsType};`
        : `  ${f.name}?: ${f.typeSpec.tsType} | null;`,
    ),
    '  rowVersion: string;',
  ];

  return `// Scaffolded by enterprise-admin-scaffold (templateVersion: ${spec.templateVersion})
// After registering the backend module and regenerating OpenAPI types, add matching
// IsResponseContract / IsRequestContract checks in src/web/src/api/contractCheck*.ts.

export interface ${entity.name}SummaryDto {
${summaryProps.join('\n')}
}

export interface ${entity.name}DetailDto {
${detailProps.join('\n')}
}

export interface Create${entity.name}Input {
${createProps.join('\n')}
}

export interface Update${entity.name}Input {
${updateProps.join('\n')}
}

export interface Toggle${entity.name}StatusInput {
  isActive: boolean;
  rowVersion: string;
  reason?: string | null;
}

export interface ${entity.name}ListParams {
  keyword?: string;
  departmentId?: string;
  isActive?: boolean;
  sortBy?: string;
  sortDir?: 'asc' | 'desc';
  page?: number;
  pageSize?: number;
}
`;
}

function renderApiFile(spec) {
  const { module: mod, entity, fields } = spec;
  const editableFields = fields.filter((f) => f.editable);

  const createBodyLines = [
    ...fields.map((f) =>
      f.required ? `          ${f.name}: body.${f.name},` : `          ${f.name}: body.${f.name} ?? null,`,
    ),
    '          departmentId: body.departmentId ?? null,',
  ];

  const updateBodyLines = [
    ...editableFields.map((f) =>
      f.required ? `          ${f.name}: body.${f.name},` : `          ${f.name}: body.${f.name} ?? null,`,
    ),
    '          rowVersion: body.rowVersion,',
  ];

  const deleteMethod = entity.softDelete
    ? `
  delete: (id: string, rowVersion: string) =>
    unwrapOpenApi<void>(
      openapiClient.DELETE('${entity.apiBasePath}/{id}', {
        params: { path: { id }, query: { rowVersion } },
      }),
      'DELETE',
    ),
`
    : '';

  return `// Scaffolded by enterprise-admin-scaffold (templateVersion: ${spec.templateVersion})
import { openapiClient, unwrapOpenApi } from '@/api/openapiClient';
import type { PagedResult } from '@/api/types';
import type {
  Create${entity.name}Input,
  ${entity.name}DetailDto,
  ${entity.name}ListParams,
  ${entity.name}SummaryDto,
  Toggle${entity.name}StatusInput,
  Update${entity.name}Input,
} from '../types';

export const ${mod.camelKey}Api = {
  list: (params: ${entity.name}ListParams = {}, signal?: AbortSignal) =>
    unwrapOpenApi<PagedResult<${entity.name}SummaryDto>>(
      openapiClient.GET('${entity.apiBasePath}', {
        params: {
          query: {
            keyword: params.keyword,
            departmentId: params.departmentId,
            isActive: params.isActive,
            sortBy: params.sortBy,
            sortDir: params.sortDir,
            page: params.page,
            pageSize: params.pageSize,
          },
        },
        signal,
      }),
      'GET',
    ),

  getById: (id: string, signal?: AbortSignal) =>
    unwrapOpenApi<${entity.name}DetailDto>(
      openapiClient.GET('${entity.apiBasePath}/{id}', {
        params: { path: { id } },
        signal,
      }),
      'GET',
    ),

  create: (body: Create${entity.name}Input) =>
    unwrapOpenApi<${entity.name}DetailDto>(
      openapiClient.POST('${entity.apiBasePath}', {
        body: {
${createBodyLines.join('\n')}
        },
      }),
      'POST',
    ),

  update: (id: string, body: Update${entity.name}Input) =>
    unwrapOpenApi<${entity.name}DetailDto>(
      openapiClient.PUT('${entity.apiBasePath}/{id}', {
        params: { path: { id } },
        body: {
${updateBodyLines.join('\n')}
        },
      }),
      'PUT',
    ),

  setActive: (id: string, body: Toggle${entity.name}StatusInput) =>
    unwrapOpenApi<${entity.name}DetailDto>(
      openapiClient.POST('${entity.apiBasePath}/{id}/status', {
        params: { path: { id } },
        body: {
          isActive: body.isActive,
          rowVersion: body.rowVersion,
          reason: body.reason ?? null,
        },
      }),
      'POST',
    ),
${deleteMethod}};
`;
}

function renderQueryKeysFile(spec) {
  const { module: mod, entity } = spec;
  return `// Scaffolded by enterprise-admin-scaffold (templateVersion: ${spec.templateVersion})
import type { ${entity.name}ListParams } from '../types';

export const ${mod.camelKey}Keys = {
  all: ['${mod.key}'] as const,
  list: (params: ${entity.name}ListParams) => ['${mod.key}', 'list', params] as const,
  detail: (id: string | null) => ['${mod.key}', 'detail', id] as const,
};
`;
}

function renderButtonCodesFile(spec) {
  const { menus } = spec;
  const lines = [
    `  CREATE: '${menus.createButtonCode}',`,
    `  EDIT: '${menus.editButtonCode}',`,
    `  TOGGLE: '${menus.toggleButtonCode}',`,
  ];
  if (menus.deleteButtonCode) {
    lines.push(`  DELETE: '${menus.deleteButtonCode}',`);
  }

  return `// Scaffolded by enterprise-admin-scaffold (templateVersion: ${spec.templateVersion})
export const BUTTON_CODES = {
${lines.join('\n')}
} as const;
`;
}

function renderLocaleFiles(spec) {
  const { module: mod, entity, fields } = spec;
  const k = mod.key;
  const zhName = escapeTsString(entity.displayName);
  const enName = escapeTsString(entity.displayNameEn);
  const zhTitle = escapeTsString(mod.displayName);
  const enTitle = escapeTsString(mod.displayNameEn);

  const zhEntries = [
    [`${k}.title`, zhTitle],
    [`${k}.listTitle`, `${zhName}列表`],
    [`${k}.empty`, `暂无${zhName}记录`],
    [`${k}.keyword`, '关键字'],
    [`${k}.keywordPlaceholder`, `搜索${zhName}`],
    [`${k}.department`, '所属部门'],
    [`${k}.departmentPlaceholder`, '请选择所属部门'],
    [`${k}.statusAll`, '全部状态'],
    [`${k}.create`, `新建${zhName}`],
    [`${k}.edit`, `编辑${zhName}`],
    [`${k}.detail`, `${zhName}详情`],
    [`${k}.created`, `${zhName}已创建`],
    [`${k}.updated`, `${zhName}已更新`],
    [`${k}.activated`, `${zhName}已启用`],
    [`${k}.deactivated`, `${zhName}已停用`],
    [`${k}.saveFail`, `保存${zhName}失败`],
    [`${k}.notLoaded`, `尚未加载${zhName}详情，请重试`],
    [`${k}.versionConflict`, `${zhName}已被其他人修改，请重新加载后再提交。`],
    [`${k}.activateConfirm`, `确认启用该${zhName}？`],
    [`${k}.deactivateConfirm`, `确认停用该${zhName}？`],
  ];

  const enEntries = [
    [`${k}.title`, enTitle],
    [`${k}.listTitle`, `${enName} List`],
    [`${k}.empty`, `No ${enName.toLowerCase()} records`],
    [`${k}.keyword`, 'Keyword'],
    [`${k}.keywordPlaceholder`, `Search ${enName.toLowerCase()}`],
    [`${k}.department`, 'Department'],
    [`${k}.departmentPlaceholder`, 'Select department'],
    [`${k}.statusAll`, 'All statuses'],
    [`${k}.create`, `Create ${enName}`],
    [`${k}.edit`, `Edit ${enName}`],
    [`${k}.detail`, `${enName} Details`],
    [`${k}.created`, `${enName} created`],
    [`${k}.updated`, `${enName} updated`],
    [`${k}.activated`, `${enName} enabled`],
    [`${k}.deactivated`, `${enName} disabled`],
    [`${k}.saveFail`, `Failed to save ${enName.toLowerCase()}`],
    [`${k}.notLoaded`, `${enName} details are not loaded yet. Please retry.`],
    [`${k}.versionConflict`, `${enName} was modified by another user. Reload and try again.`],
    [`${k}.activateConfirm`, `Enable this ${enName.toLowerCase()}?`],
    [`${k}.deactivateConfirm`, `Disable this ${enName.toLowerCase()}?`],
  ];

  if (entity.softDelete) {
    zhEntries.push(
      [`${k}.deleted`, `${zhName}已删除`],
      [`${k}.deleteConfirm`, `确认删除该${zhName}？`],
      [`${k}.deleteDesc`, '删除后将从默认列表中隐藏，历史审计记录保持保留。'],
    );
    enEntries.push(
      [`${k}.deleted`, `${enName} deleted`],
      [`${k}.deleteConfirm`, `Delete this ${enName.toLowerCase()}?`],
      [`${k}.deleteDesc`, 'The record will be hidden from default lists while audit history is preserved.'],
    );
  }

  for (const f of fields) {
    zhEntries.push([`${k}.field.${f.name}`, escapeTsString(f.label)]);
    enEntries.push([`${k}.field.${f.name}`, escapeTsString(f.labelEn)]);
    if (f.required) {
      zhEntries.push([`${k}.field.${f.name}.required`, `请输入${escapeTsString(f.label)}`]);
      enEntries.push([`${k}.field.${f.name}.required`, `Enter ${escapeTsString(f.labelEn)}`]);
    }
  }

  zhEntries.push(
    [`modules.name.${k}`, zhTitle],
    [`errors.${entity.errorPrefix}_VERSION_CONFLICT`, `${zhName}已被其他人修改，请刷新后重试。`],
    [`errors.${entity.errorPrefix}_NOT_FOUND`, `${zhName}不存在或无权访问。`],
  );
  enEntries.push(
    [`modules.name.${k}`, enTitle],
    [`errors.${entity.errorPrefix}_VERSION_CONFLICT`, `${enName} changed. Refresh and try again.`],
    [`errors.${entity.errorPrefix}_NOT_FOUND`, `${enName} not found or inaccessible.`],
  );

  const formatMap = (entries) =>
    `// Scaffolded by enterprise-admin-scaffold (templateVersion: ${spec.templateVersion})
const messages = {
${entries.map(([key, val]) => `  '${key}': '${val}',`).join('\n')}
} satisfies Record<string, string>;

export default messages;
`;

  return {
    zh: formatMap(zhEntries),
    en: formatMap(enEntries),
  };
}

function renderRoutesFile(spec) {
  const { module: mod, entity, permissions, menus } = spec;
  const zhName = escapeTsString(entity.displayName);
  const enName = escapeTsString(entity.displayNameEn);
  const zhTitle = escapeTsString(mod.displayName);
  const enTitle = escapeTsString(mod.displayNameEn);

  const menuLabels = [
    `  '${menus.menuCode}': { zh: '${zhTitle}', en: '${enTitle}' },`,
    `  '${menus.createButtonCode}': { zh: '新建${zhName}', en: 'Create ${enName}' },`,
    `  '${menus.editButtonCode}': { zh: '编辑${zhName}', en: 'Edit ${enName}' },`,
    `  '${menus.toggleButtonCode}': { zh: '启停${zhName}', en: 'Toggle ${enName}' },`,
  ];
  if (menus.deleteButtonCode) {
    menuLabels.push(`  '${menus.deleteButtonCode}': { zh: '删除${zhName}', en: 'Delete ${enName}' },`);
  }

  return `// Scaffolded by enterprise-admin-scaffold (templateVersion: ${spec.templateVersion})
import { page } from '@/app/router/featureRoute';
import { registerBuiltInMenuLabels, registerFeatureMessages } from '@/shared/i18n';

import zh from './locales/zh-CN';
import en from './locales/en-US';

registerFeatureMessages(zh, en);

registerBuiltInMenuLabels(
  {
${menuLabels.join('\n')}
  },
  {
    '${permissions.read}': 'View ${enTitle}',
    '${permissions.manage}': 'Manage ${enTitle}',
  },
);

export const ${mod.camelKey}Feature = {
  routes: [
    page('${mod.routePath}', '${mod.componentKey}', '${permissions.read}', () => import('./pages/${mod.componentKey}'), {
      title: '${zhTitle}',
      titleKey: '${mod.key}.title',
      moduleKey: '${mod.key}',
    }),
  ],
};
`;
}

function renderListColumn(field, moduleKey) {
  const titleExpr = `t('${moduleKey}.field.${field.name}')`;
  if (field.type === 'bool') {
    return `      {
        title: ${titleExpr},
        dataIndex: '${field.name}',
        key: '${field.name}',
        width: 100,
        render: (val: boolean | null | undefined) =>
          val === null || val === undefined ? (
            '-'
          ) : (
            <Tag color={val ? 'success' : 'default'} icon={val ? <CheckCircleOutlined /> : <StopOutlined />}>
              {val ? t('common.yes') : t('common.no')}
            </Tag>
          ),
      },`;
  }
  if (field.type === 'datetime') {
    return `      {
        title: ${titleExpr},
        dataIndex: '${field.name}',
        key: '${field.name}',
        width: 170,
        render: (val: string | null | undefined) => (val ? formatDateTime(val) : '-'),
      },`;
  }
  if (field.type === 'text') {
    return `      {
        title: ${titleExpr},
        dataIndex: '${field.name}',
        key: '${field.name}',
        ellipsis: true,
        render: (val: string | null | undefined) => val || '-',
      },`;
  }
  if (!field.required) {
    return `      {
        title: ${titleExpr},
        dataIndex: '${field.name}',
        key: '${field.name}',
        width: 140,
        render: (val: string | number | null | undefined) => (val === null || val === undefined || val === '' ? '-' : val),
      },`;
  }
  return `      { title: ${titleExpr}, dataIndex: '${field.name}', key: '${field.name}', width: 150 },`;
}

function renderDetailItem(field, moduleKey) {
  const labelExpr = `t('${moduleKey}.field.${field.name}')`;
  if (field.type === 'bool') {
    return `              <Descriptions.Item label={${labelExpr}}>
                {detailQuery.data.${field.name} === null || detailQuery.data.${field.name} === undefined ? (
                  <Typography.Text type="secondary">{t('common.none')}</Typography.Text>
                ) : (
                  <Tag
                    color={detailQuery.data.${field.name} ? 'success' : 'default'}
                    icon={detailQuery.data.${field.name} ? <CheckCircleOutlined /> : <StopOutlined />}
                  >
                    {detailQuery.data.${field.name} ? t('common.yes') : t('common.no')}
                  </Tag>
                )}
              </Descriptions.Item>`;
  }
  if (field.type === 'datetime') {
    return `              <Descriptions.Item label={${labelExpr}}>
                {detailQuery.data.${field.name} ? formatDateTime(detailQuery.data.${field.name}) : <Typography.Text type="secondary">{t('common.none')}</Typography.Text>}
              </Descriptions.Item>`;
  }
  if (field.required) {
    return `              <Descriptions.Item label={${labelExpr}}>{detailQuery.data.${field.name}}</Descriptions.Item>`;
  }
  return `              <Descriptions.Item label={${labelExpr}}>
                {detailQuery.data.${field.name} ?? <Typography.Text type="secondary">{t('common.none')}</Typography.Text>}
              </Descriptions.Item>`;
}

function renderFormItem(field, moduleKey) {
  const labelExpr = `t('${moduleKey}.field.${field.name}')`;
  const rulesProp = field.required
    ? `\n              rules={[{ required: true, message: t('${moduleKey}.field.${field.name}.required') }]}`
    : '';
  const disabledAttr = !field.editable ? ' disabled={Boolean(editingId)}' : '';

  if (field.type === 'text') {
    return `            <Form.Item label={${labelExpr}} name="${field.name}"${rulesProp}>
              <Input.TextArea rows={3} maxLength={${field.maxLength ?? 500}}${disabledAttr} />
            </Form.Item>`;
  }
  if (field.type === 'int') {
    const minAttr = field.min !== null ? ` min={${field.min}}` : '';
    const maxAttr = field.max !== null ? ` max={${field.max}}` : '';
    return `            <Form.Item label={${labelExpr}} name="${field.name}"${rulesProp}>
              <InputNumber precision={0}${minAttr}${maxAttr} style={{ width: '100%' }}${disabledAttr} />
            </Form.Item>`;
  }
  if (field.type === 'decimal') {
    return `            <Form.Item label={${labelExpr}} name="${field.name}"${rulesProp}>
              <Input maxLength={32}${disabledAttr} />
            </Form.Item>`;
  }
  if (field.type === 'bool') {
    return `            <Form.Item label={${labelExpr}} name="${field.name}" valuePropName="checked">
              <Switch${disabledAttr} />
            </Form.Item>`;
  }
  if (field.type === 'date') {
    return `            <Form.Item label={${labelExpr}} name="${field.name}"${rulesProp}>
              <DatePicker style={{ width: '100%' }}${disabledAttr} />
            </Form.Item>`;
  }
  if (field.type === 'datetime') {
    return `            <Form.Item label={${labelExpr}} name="${field.name}"${rulesProp}>
              <DatePicker showTime style={{ width: '100%' }}${disabledAttr} />
            </Form.Item>`;
  }
  return `            <Form.Item label={${labelExpr}} name="${field.name}"${rulesProp}>
              <Input maxLength={${field.maxLength ?? 100}}${disabledAttr} />
            </Form.Item>`;
}

function renderHydrateExpr(field) {
  if (field.type === 'date' || field.type === 'datetime') {
    return `        ${field.name}: editDetailQuery.data.${field.name} ? dayjs(editDetailQuery.data.${field.name}) : undefined,`;
  }
  if (field.type === 'bool') {
    return `        ${field.name}: Boolean(editDetailQuery.data.${field.name}),`;
  }
  if (field.required) {
    return `        ${field.name}: editDetailQuery.data.${field.name},`;
  }
  return `        ${field.name}: editDetailQuery.data.${field.name} ?? undefined,`;
}

function renderSerializeExpr(field) {
  if (field.type === 'string' || field.type === 'text' || field.type === 'decimal') {
    return field.required
      ? `          ${field.name}: values.${field.name}.trim(),`
      : `          ${field.name}: values.${field.name}?.trim() ? values.${field.name}.trim() : null,`;
  }
  if (field.type === 'date') {
    return field.required
      ? `          ${field.name}: values.${field.name}.format('YYYY-MM-DD'),`
      : `          ${field.name}: values.${field.name} ? values.${field.name}.format('YYYY-MM-DD') : null,`;
  }
  if (field.type === 'datetime') {
    return field.required
      ? `          ${field.name}: values.${field.name}.toISOString(),`
      : `          ${field.name}: values.${field.name} ? values.${field.name}.toISOString() : null,`;
  }
  if (field.type === 'bool') {
    return `          ${field.name}: Boolean(values.${field.name}),`;
  }
  return field.required
    ? `          ${field.name}: values.${field.name},`
    : `          ${field.name}: values.${field.name} ?? null,`;
}

function renderPageFile(spec) {
  const { module: mod, entity, permissions, fields } = spec;
  const listFields = fields.filter((f) => f.showInList);
  const editableFields = fields.filter((f) => f.editable);
  const hasSearchable = fields.some((f) => f.searchable);
  const hasInputField = hasSearchable || fields.some((f) => f.type === 'string' || f.type === 'text' || f.type === 'decimal');
  const hasInt = fields.some((f) => f.type === 'int');
  const hasBool = fields.some((f) => f.type === 'bool');
  const hasDateLike = fields.some((f) => f.type === 'date' || f.type === 'datetime');
  const hasCreateDefaults = fields.some((f) => f.type === 'bool');

  const antdImports = [
    'App as AntdApp',
    'Button',
    ...(hasDateLike ? ['DatePicker'] : []),
    'Descriptions',
    'Form',
    ...(hasInputField ? ['Input'] : []),
    ...(hasInt ? ['InputNumber'] : []),
    'Popconfirm',
    'Select',
    'Space',
    ...(hasBool ? ['Switch'] : []),
    'Tag',
    'Typography',
    'type TableColumnsType',
  ];

  const iconImports = [
    'CheckCircleOutlined',
    ...(entity.softDelete ? ['DeleteOutlined'] : []),
    'EditOutlined',
    'EyeOutlined',
    'PlusOutlined',
    'StopOutlined',
  ];

  const formFieldsType = [
    ...fields.map((f) => `  ${f.name}${f.required ? '' : '?'}: ${tsFormFieldType(f)};`),
    '  departmentId?: string;',
  ];

  const validFieldNames = [...fields.map((f) => `'${f.name}'`), "'departmentId'"];

  const createDefaultsLines = fields
    .filter((f) => f.type === 'bool')
    .map((f) => `${f.name}: false`);

  const deleteHookBlock = entity.softDelete
    ? `
  const canDelete = canManage && hasButton(BUTTON_CODES.DELETE);

  const deleteMutation = useMutation({
    mutationFn: (record: ${entity.name}SummaryDto) => ${mod.camelKey}Api.delete(record.id, record.rowVersion),
    onSuccess: async (_res, record) => {
      message.success(t('${mod.key}.deleted'));
      if (detailId === record.id) {
        setDetailId(null);
      }
      await qc.invalidateQueries({ queryKey: ${mod.camelKey}Keys.all });
    },
    onError: (err) => {
      if (err instanceof ApiError && err.code === '${entity.errorPrefix}_VERSION_CONFLICT') {
        void qc.invalidateQueries({ queryKey: ${mod.camelKey}Keys.all });
      }
    },
  });

  const deleteRecord = deleteMutation.mutate;
`
    : '';

  const deleteActionButton = entity.softDelete
    ? `
            {canDelete && (
              <Popconfirm
                title={t('${mod.key}.deleteConfirm')}
                description={t('${mod.key}.deleteDesc')}
                onConfirm={() => deleteRecord(record)}
                okText={t('common.confirm')}
                cancelText={t('common.cancel')}
              >
                <Button type="link" size="small" danger icon={<DeleteOutlined />}>
                  {t('common.delete')}
                </Button>
              </Popconfirm>
            )}`
    : '';

  const colDeps = [
    ...(entity.softDelete ? ['canDelete'] : []),
    'canEdit',
    'canToggle',
    ...(entity.softDelete ? ['deleteRecord'] : []),
    'formatDateTime',
    'openEdit',
    't',
    'toggleRecord',
  ];

  const keywordSearchItem = hasSearchable
    ? `              <Form.Item name="keyword" label={t('${mod.key}.keyword')} style={{ marginBottom: 12 }}>
                <Input allowClear placeholder={t('${mod.key}.keywordPlaceholder')} style={{ width: 200 }} />
              </Form.Item>\n`
    : '';

  return `// Scaffolded by enterprise-admin-scaffold (templateVersion: ${spec.templateVersion})
import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { PageContainer } from '@ant-design/pro-components/layout';
import {
  ${antdImports.join(',\n  ')},
} from 'antd';
import {
  ${iconImports.join(',\n  ')},
} from '@ant-design/icons';
${hasDateLike ? "import dayjs, { type Dayjs } from 'dayjs';\n" : ''}import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { useSearchParams } from 'react-router-dom';
import { ApiError } from '@/api/client';
import { useAuth } from '@/app/providers/AuthContext';
import { useDisplayFormat } from '@/app/providers/UserPreferencesContext';
import { AdminTable } from '@/shared/components/AdminTable';
import { DetailDrawer, EditDrawer } from '@/shared/components/EditDrawer';
import { DepartmentTreeSelect } from '@/shared/components/OrgSelectors';
import { SearchForm } from '@/shared/components/SearchForm';
import { applyApiFormError } from '@/shared/utils/formErrors';
import { useI18n } from '@/shared/i18n';
import { ${mod.camelKey}Api } from '../api';
import { ${mod.camelKey}Keys } from '../api/queryKeys';
import { BUTTON_CODES } from '../constants/buttonCodes';
import type { ${entity.name}SummaryDto } from '../types';

interface ${entity.name}SearchValues {
  keyword?: string;
  departmentId?: string;
  isActive?: 'true' | 'false';
}

interface ${entity.name}FormValues {
${formFieldsType.join('\n')}
}

const EMPTY_ITEMS: ${entity.name}SummaryDto[] = [];
const EMPTY_KEYS: React.Key[] = [];
const VALID_FORM_FIELDS = new Set([${validFieldNames.join(', ')}]);

export const ${mod.componentKey}: React.FC = () => {
  const { message } = AntdApp.useApp();
  const { t } = useI18n();
  const { hasPermission, hasButton } = useAuth();
  const { formatDateTime } = useDisplayFormat();
  const qc = useQueryClient();
  const [searchParams, setSearchParams] = useSearchParams();

  const canManage = hasPermission('${permissions.manage}');
  const canCreate = canManage && hasButton(BUTTON_CODES.CREATE);
  const canEdit = canManage && hasButton(BUTTON_CODES.EDIT);
  const canToggle = canManage && hasButton(BUTTON_CODES.TOGGLE);

  const rawPage = Number(searchParams.get('page') ?? '1');
  const rawPageSize = Number(searchParams.get('pageSize') ?? '20');
  const page = Number.isFinite(rawPage) ? Math.max(1, Math.trunc(rawPage)) : 1;
  const pageSize = Number.isFinite(rawPageSize) ? Math.min(100, Math.max(10, Math.trunc(rawPageSize))) : 20;
  const keyword = searchParams.get('keyword') ?? '';
  const departmentId = searchParams.get('departmentId') ?? undefined;
  const isActiveParam = searchParams.get('isActive');
  const isActive = isActiveParam === 'true' ? true : isActiveParam === 'false' ? false : undefined;

  const [searchForm] = Form.useForm<${entity.name}SearchValues>();
  const searchParamsKey = searchParams.toString();
  const [selectionState, setSelectionState] = useState<{ key: string; ids: React.Key[] }>({
    key: searchParamsKey,
    ids: [],
  });
  const selectedRowKeys = useMemo(
    () => (selectionState.key === searchParamsKey ? selectionState.ids : EMPTY_KEYS),
    [searchParamsKey, selectionState],
  );
  const setSelectedRowKeys = useCallback(
    (ids: React.Key[]) => setSelectionState({ key: searchParamsKey, ids }),
    [searchParamsKey],
  );

  const [editDrawerOpen, setEditDrawerOpen] = useState(false);
  const [editingId, setEditingId] = useState<string | null>(null);
  const [editForm] = Form.useForm<${entity.name}FormValues>();
  const [formDirty, setFormDirty] = useState(false);
  const [formError, setFormError] = useState<string | null>(null);
  const [conflictMsg, setConflictMsg] = useState<string | null>(null);
  const [detailId, setDetailId] = useState<string | null>(null);
  const hydratedEditKeyRef = useRef<string | null>(null);

  useEffect(() => {
    searchForm.setFieldsValue({
      keyword: keyword || undefined,
      departmentId,
      isActive: isActiveParam === 'true' || isActiveParam === 'false' ? isActiveParam : undefined,
    });
  }, [departmentId, isActiveParam, keyword, searchForm]);

  const listParams = useMemo(
    () => ({
      page,
      pageSize,
      keyword: keyword || undefined,
      departmentId,
      isActive,
    }),
    [departmentId, isActive, keyword, page, pageSize],
  );

  const listQuery = useQuery({
    queryKey: ${mod.camelKey}Keys.list(listParams),
    queryFn: ({ signal }) => ${mod.camelKey}Api.list(listParams, signal),
    placeholderData: keepPreviousData,
  });

  const editDetailQuery = useQuery({
    queryKey: ${mod.camelKey}Keys.detail(editingId),
    queryFn: ({ signal }) => ${mod.camelKey}Api.getById(editingId!, signal),
    enabled: editDrawerOpen && Boolean(editingId),
    staleTime: 0,
  });

  const detailQuery = useQuery({
    queryKey: ${mod.camelKey}Keys.detail(detailId),
    queryFn: ({ signal }) => ${mod.camelKey}Api.getById(detailId!, signal),
    enabled: Boolean(detailId),
    staleTime: 0,
  });

  useEffect(() => {
    if (!editDrawerOpen) {
      hydratedEditKeyRef.current = null;
      return;
    }
    if (!editingId) {
      if (hydratedEditKeyRef.current !== '__create__') {
        editForm.resetFields();${hasCreateDefaults ? `\n        editForm.setFieldsValue({ ${createDefaultsLines.join(', ')} });` : ''}
        hydratedEditKeyRef.current = '__create__';
      }
      return;
    }
    if (
      editDetailQuery.data
      && !editDetailQuery.isFetching
      && !editDetailQuery.isError
      && hydratedEditKeyRef.current !== editingId
    ) {
      editForm.resetFields();
      editForm.setFieldsValue({
${fields.map(renderHydrateExpr).join('\n')}
        departmentId: editDetailQuery.data.departmentId,
      });
      hydratedEditKeyRef.current = editingId;
    }
  }, [editDetailQuery.data, editDetailQuery.isError, editDetailQuery.isFetching, editDrawerOpen, editForm, editingId]);

  const updateUrl = useCallback(
    (next: { page?: number; pageSize?: number; keyword?: string; departmentId?: string; isActive?: string }) => {
      const params = new URLSearchParams();
      if (next.page && next.page > 1) params.set('page', String(next.page));
      if (next.pageSize && next.pageSize !== 20) params.set('pageSize', String(next.pageSize));
      if (next.keyword?.trim()) params.set('keyword', next.keyword.trim());
      if (next.departmentId) params.set('departmentId', next.departmentId);
      if (next.isActive) params.set('isActive', next.isActive);
      setSearchParams(params);
    },
    [setSearchParams],
  );

  const closeEditDrawer = useCallback(() => {
    setEditDrawerOpen(false);
    setEditingId(null);
    setFormDirty(false);
    setFormError(null);
    setConflictMsg(null);
    editForm.resetFields();
  }, [editForm]);

  const saveMutation = useMutation({
    mutationFn: async (values: ${entity.name}FormValues) => {
      if (editingId) {
        const current = editDetailQuery.data;
        if (!current) throw new Error(t('${mod.key}.notLoaded'));
        return ${mod.camelKey}Api.update(editingId, {
${editableFields.map(renderSerializeExpr).join('\n')}
          rowVersion: current.rowVersion,
        });
      }
      return ${mod.camelKey}Api.create({
${fields.map(renderSerializeExpr).join('\n')}
        departmentId: values.departmentId ?? null,
      });
    },
    onSuccess: async () => {
      message.success(editingId ? t('${mod.key}.updated') : t('${mod.key}.created'));
      closeEditDrawer();
      await qc.invalidateQueries({ queryKey: ${mod.camelKey}Keys.all });
    },
    onError: (err) => {
      if (err instanceof ApiError && err.status === 409 && err.code === '${entity.errorPrefix}_VERSION_CONFLICT') {
        setConflictMsg(err.localizedMessage ?? t('${mod.key}.versionConflict'));
        return;
      }
      const applied = applyApiFormError(editForm, err, {
        validFields: VALID_FORM_FIELDS,
        fallbackMessage: t('${mod.key}.saveFail'),
      });
      setFormError(applied.bannerMessage);
    },
  });

  const toggleMutation = useMutation({
    mutationFn: (record: ${entity.name}SummaryDto) =>
      ${mod.camelKey}Api.setActive(record.id, {
        isActive: !record.isActive,
        rowVersion: record.rowVersion,
        reason: null,
      }),
    onSuccess: async (_res, record) => {
      message.success(record.isActive ? t('${mod.key}.deactivated') : t('${mod.key}.activated'));
      await qc.invalidateQueries({ queryKey: ${mod.camelKey}Keys.all });
    },
    onError: (err) => {
      if (err instanceof ApiError && err.code === '${entity.errorPrefix}_VERSION_CONFLICT') {
        void qc.invalidateQueries({ queryKey: ${mod.camelKey}Keys.all });
      }
    },
  });

  const toggleRecord = toggleMutation.mutate;
${deleteHookBlock}
  const openCreate = useCallback(() => {
    setEditingId(null);
    setFormDirty(false);
    setFormError(null);
    setConflictMsg(null);
    setEditDrawerOpen(true);
  }, []);

  const openEdit = useCallback((record: ${entity.name}SummaryDto) => {
    setEditingId(record.id);
    setFormDirty(false);
    setFormError(null);
    setConflictMsg(null);
    setEditDrawerOpen(true);
  }, []);

  const columns = useMemo<TableColumnsType<${entity.name}SummaryDto>>(
    () => [
${listFields.map((f) => renderListColumn(f, mod.key)).join('\n')}
      { title: t('${mod.key}.department'), dataIndex: 'departmentName', key: 'departmentName', width: 160 },
      {
        title: t('common.status'),
        dataIndex: 'isActive',
        key: 'isActive',
        width: 100,
        render: (active: boolean) => (
          <Tag color={active ? 'success' : 'default'} icon={active ? <CheckCircleOutlined /> : <StopOutlined />}>
            {active ? t('common.enabled') : t('common.disabled')}
          </Tag>
        ),
      },
      {
        title: t('common.updatedAt'),
        dataIndex: 'updatedAtUtc',
        key: 'updatedAtUtc',
        width: 170,
        render: (val: string) => formatDateTime(val),
      },
      {
        title: t('common.actions'),
        key: 'actions',
        width: ${entity.softDelete ? 260 : 210},
        fixed: 'right',
        render: (_, record) => (
          <Space size="small">
            <Button type="link" size="small" icon={<EyeOutlined />} onClick={() => setDetailId(record.id)}>
              {t('common.detail')}
            </Button>
            {canEdit && (
              <Button type="link" size="small" icon={<EditOutlined />} onClick={() => openEdit(record)}>
                {t('common.edit')}
              </Button>
            )}
            {canToggle && (
              <Popconfirm
                title={record.isActive ? t('${mod.key}.deactivateConfirm') : t('${mod.key}.activateConfirm')}
                onConfirm={() => toggleRecord(record)}
                okText={t('common.confirm')}
                cancelText={t('common.cancel')}
              >
                <Button
                  type="link"
                  size="small"
                  danger={record.isActive}
                  icon={record.isActive ? <StopOutlined /> : <CheckCircleOutlined />}
                >
                  {record.isActive ? t('common.disable') : t('common.enable')}
                </Button>
              </Popconfirm>
            )}${deleteActionButton}
          </Space>
        ),
      },
    ],
    [${colDeps.join(', ')}],
  );

  const refetchList = listQuery.refetch;
  const handleRefresh = useCallback(() => {
    void refetchList();
  }, [refetchList]);

  const handlePageChange = useCallback(
    (nextPage: number, nextPageSize: number) => {
      setSelectedRowKeys([]);
      updateUrl({
        page: nextPage,
        pageSize: nextPageSize,
        keyword,
        departmentId,
        isActive: isActiveParam ?? undefined,
      });
    },
    [departmentId, isActiveParam, keyword, setSelectedRowKeys, updateUrl],
  );

  const tableSelection = useMemo(
    () => ({
      selectedRowKeys,
      onChange: setSelectedRowKeys,
    }),
    [selectedRowKeys, setSelectedRowKeys],
  );

  return (
    <PageContainer
      title={<h1>{t('${mod.key}.title')}</h1>}
      extra={
        canCreate ? (
          <Button type="primary" icon={<PlusOutlined />} onClick={openCreate}>
            {t('${mod.key}.create')}
          </Button>
        ) : undefined
      }
    >
      <div className="page-stack">
        <SearchForm<${entity.name}SearchValues>
          form={searchForm}
          loading={listQuery.isFetching}
          defaultExpanded={Boolean(isActiveParam)}
          onSearch={(values) => {
            setSelectedRowKeys([]);
            updateUrl({
              page: 1,
              pageSize,
              keyword: values.keyword,
              departmentId: values.departmentId,
              isActive: values.isActive,
            });
          }}
          onReset={() => {
            setSelectedRowKeys([]);
            updateUrl({ page: 1, pageSize });
          }}
          primaryFields={
            <>
${keywordSearchItem}              <Form.Item name="departmentId" label={t('${mod.key}.department')} style={{ marginBottom: 12 }}>
                <DepartmentTreeSelect placeholder={t('${mod.key}.departmentPlaceholder')} style={{ width: 220 }} />
              </Form.Item>
            </>
          }
          advancedFields={
            <Form.Item name="isActive" label={t('common.status')} style={{ marginBottom: 12 }}>
              <Select
                allowClear
                placeholder={t('${mod.key}.statusAll')}
                style={{ width: 150 }}
                options={[
                  { value: 'true', label: t('common.enabled') },
                  { value: 'false', label: t('common.disabled') },
                ]}
              />
            </Form.Item>
          }
        />

        <AdminTable<${entity.name}SummaryDto>
          tableKey="${mod.key}.list"
          rowKey="id"
          title={t('${mod.key}.listTitle')}
          columns={columns}
          dataSource={listQuery.data?.items ?? EMPTY_ITEMS}
          loading={listQuery.isLoading || listQuery.isFetching}
          error={listQuery.isError ? listQuery.error : undefined}
          onRetry={handleRefresh}
          onRefresh={handleRefresh}
          total={listQuery.data?.total ?? 0}
          page={page}
          pageSize={pageSize}
          onPageChange={handlePageChange}
          selection={tableSelection}
          emptyDescription={t('${mod.key}.empty')}
        />

        <EditDrawer
          open={editDrawerOpen}
          title={editingId ? t('${mod.key}.edit') : t('${mod.key}.create')}
          loading={Boolean(editingId) && (editDetailQuery.isLoading || editDetailQuery.isFetching)}
          loadError={editingId && editDetailQuery.isError ? editDetailQuery.error : undefined}
          onRetryLoad={() => {
            hydratedEditKeyRef.current = null;
            void editDetailQuery.refetch();
          }}
          submitting={saveMutation.isPending}
          isDirty={formDirty}
          errorMessage={formError}
          conflictMessage={conflictMsg}
          onReloadConflict={() => {
            setConflictMsg(null);
            setFormDirty(false);
            hydratedEditKeyRef.current = null;
            void editDetailQuery.refetch();
          }}
          onClose={closeEditDrawer}
          onSubmit={() => {
            setFormError(null);
            setConflictMsg(null);
            void editForm
              .validateFields()
              .then((vals) => saveMutation.mutate(vals))
              .catch(() => {});
          }}
        >
          <Form<${entity.name}FormValues>
            form={editForm}
            layout="vertical"
            onValuesChange={() => setFormDirty(true)}
          >
            {!editingId && (
              <Form.Item label={t('${mod.key}.department')} name="departmentId">
                <DepartmentTreeSelect
                  disableInactive
                  placeholder={t('${mod.key}.departmentPlaceholder')}
                />
              </Form.Item>
            )}
${fields.map((f) => renderFormItem(f, mod.key)).join('\n')}
          </Form>
        </EditDrawer>

        <DetailDrawer
          open={Boolean(detailId)}
          title={t('${mod.key}.detail')}
          loading={detailQuery.isLoading}
          error={detailQuery.isError ? detailQuery.error : undefined}
          onRetry={() => void detailQuery.refetch()}
          onClose={() => setDetailId(null)}
        >
          {detailQuery.data && (
            <Descriptions bordered size="small" column={1}>
${fields.map((f) => renderDetailItem(f, mod.key)).join('\n')}
              <Descriptions.Item label={t('${mod.key}.department')}>
                {detailQuery.data.departmentName}
              </Descriptions.Item>
              <Descriptions.Item label={t('common.status')}>
                <Tag
                  color={detailQuery.data.isActive ? 'success' : 'default'}
                  icon={detailQuery.data.isActive ? <CheckCircleOutlined /> : <StopOutlined />}
                >
                  {detailQuery.data.isActive ? t('common.enabled') : t('common.disabled')}
                </Tag>
              </Descriptions.Item>
              <Descriptions.Item label={t('common.createdAt')}>
                {formatDateTime(detailQuery.data.createdAtUtc)}
              </Descriptions.Item>
              <Descriptions.Item label={t('common.updatedAt')}>
                {formatDateTime(detailQuery.data.updatedAtUtc)}
              </Descriptions.Item>
            </Descriptions>
          )}
        </DetailDrawer>
      </div>
    </PageContainer>
  );
};
`;
}

/**
 * Produces deterministic frontend file entries sorted by workspace-relative POSIX path.
 */
export function renderFrontendFiles(spec) {
  const { module: mod } = spec;
  const base = `src/web/src/features/${mod.key}`;
  const locales = renderLocaleFiles(spec);

  return [
    {
      relativePath: `${base}/api/index.ts`,
      layer: 'frontend',
      purpose: 'Typed API client calls via openapiClient + unwrapOpenApi',
      content: renderApiFile(spec),
    },
    {
      relativePath: `${base}/api/queryKeys.ts`,
      layer: 'frontend',
      purpose: 'TanStack Query cache key factory',
      content: renderQueryKeysFile(spec),
    },
    {
      relativePath: `${base}/constants/buttonCodes.ts`,
      layer: 'frontend',
      purpose: 'UI button permission code constants matching ModuleManifest',
      content: renderButtonCodesFile(spec),
    },
    {
      relativePath: `${base}/locales/en-US.ts`,
      layer: 'frontend',
      purpose: 'en-US feature locale dictionary with 100% key/placeholder parity',
      content: locales.en,
    },
    {
      relativePath: `${base}/locales/zh-CN.ts`,
      layer: 'frontend',
      purpose: 'zh-CN feature locale dictionary with 100% key/placeholder parity',
      content: locales.zh,
    },
    {
      relativePath: `${base}/pages/${mod.componentKey}.tsx`,
      layer: 'frontend',
      purpose: 'F05 list/search/edit/detail CRUD skeleton with URL filters, dirty guard, and 409 conflict reload',
      content: renderPageFile(spec),
    },
    {
      relativePath: `${base}/routes.ts`,
      layer: 'frontend',
      purpose: 'Frontend feature route, lazy page loader, and i18n/menu label registration',
      content: renderRoutesFile(spec),
    },
    {
      relativePath: `${base}/types/index.ts`,
      layer: 'frontend',
      purpose: 'Frontend DTO & request input type definitions for OpenAPI contract verification',
      content: renderTypesFile(spec),
    },
  ];
}
