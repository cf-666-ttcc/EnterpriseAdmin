import React, { useMemo, useState } from 'react';
import {
  Alert,
  App as AntdApp,
  Button,
  Input,
  Modal,
  Result,
  Space,
  Steps,
  Table,
  Tag,
  Typography,
  Upload,
} from 'antd';
import type { ColumnsType } from 'antd/es/table';
import {
  CheckCircleOutlined,
  CloseCircleOutlined,
  InboxOutlined,
  ScheduleOutlined,
  UploadOutlined,
} from '@ant-design/icons';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import Papa from 'papaparse';
import { useNavigate } from 'react-router-dom';
import { ApiError } from '@/api/client';
import type { CurrencyCode } from '@/api/types';
import { isValidDecimalAmount } from '@/shared/utils/format';
import { translate, useI18n } from '@/shared/i18n';
import { jobsKeys } from '@/features/jobs/api/queryKeys';
import { expenseApi } from '../api';
import type { ExpenseImportRowInput } from '../types';

const VALID_CURRENCIES = new Set<CurrencyCode>(['CNY', 'USD', 'EUR']);
const MAX_IMPORT_ROWS = 500;
const MAX_REASON_LENGTH = 900;

export interface ParsedImportRow {
  rowNumber: number;
  currencyRaw: string;
  currency: CurrencyCode;
  amount: string;
  reason: string;
  errorKeys: string[];
}

function isHeaderRow(cells: string[]): boolean {
  if (cells.length < 3) return false;
  const c0 = (cells[0] ?? '').trim().toLowerCase();
  const c1 = (cells[1] ?? '').trim().toLowerCase();
  const c2 = (cells[2] ?? '').trim().toLowerCase();
  return (
    (c0 === 'currency' || c0 === '币种') &&
    (c1 === 'amount' || c1 === '金额') &&
    (c2 === 'reason' || c2 === '事由' || c2 === '申请事由')
  );
}

// eslint-disable-next-line react-refresh/only-export-components
export function parseCsvRows(csv: string): { rows: ParsedImportRow[]; globalError?: string } {
  const normalized = csv.replace(/^\uFEFF/, '');
  if (!normalized.trim()) {
    return { rows: [], globalError: translate('expenses.import.empty') };
  }

  const parsed = Papa.parse<string[]>(normalized, {
    delimiter: ',',
    skipEmptyLines: 'greedy',
  });

  const nonEmptyRows = parsed.data
    .map((cells) => cells.map((cell) => String(cell ?? '')))
    .filter((cells) => cells.some((cell) => cell.trim().length > 0));

  if (nonEmptyRows.length === 0) {
    return { rows: [], globalError: translate('expenses.import.empty') };
  }

  const dataRows = isHeaderRow(nonEmptyRows[0]!) ? nonEmptyRows.slice(1) : nonEmptyRows;
  if (dataRows.length === 0) {
    return { rows: [], globalError: translate('expenses.import.headerOnly') };
  }

  if (dataRows.length > MAX_IMPORT_ROWS) {
    return {
      rows: [],
      globalError: translate('expenses.import.tooMany', { limit: MAX_IMPORT_ROWS, total: dataRows.length }),
    };
  }

  const rows: ParsedImportRow[] = dataRows.map((cells, index) => {
    const rowNumber = index + 1;
    const currencyRaw = (cells[0] ?? '').trim().toUpperCase();
    const amount = (cells[1] ?? '').trim();
    const reason = cells.slice(2).join(',').trim();
    const errorKeys: string[] = [];

    if (!VALID_CURRENCIES.has(currencyRaw as CurrencyCode)) {
      errorKeys.push('expenses.import.currencyInvalid');
    }
    if (!isValidDecimalAmount(amount)) {
      errorKeys.push('expenses.import.amountInvalid');
    }
    if (reason.length < 2) {
      errorKeys.push('expenses.import.reasonMin');
    } else if (reason.length > MAX_REASON_LENGTH) {
      errorKeys.push('expenses.import.reasonMax');
    }

    return {
      rowNumber,
      currencyRaw: currencyRaw || '-',
      currency: (VALID_CURRENCIES.has(currencyRaw as CurrencyCode) ? currencyRaw : 'CNY') as CurrencyCode,
      amount,
      reason,
      errorKeys,
    };
  });

  return { rows };
}

function extractServerRowErrors(error: unknown): Map<number, string[]> {
  const map = new Map<number, string[]>();
  if (!(error instanceof ApiError) || !error.fieldErrors) return map;
  for (const [key, messages] of Object.entries(error.fieldErrors)) {
    const match = /^row\[(\d+)\]/i.exec(key);
    if (match?.[1] && messages?.length) {
      const rowNum = Number(match[1]);
      map.set(rowNum, [...(map.get(rowNum) ?? []), ...messages]);
    }
  }
  return map;
}

function createBatchKey(): string {
  return `web-${Date.now()}-${Math.random().toString(36).slice(2, 8)}`;
}

export interface ExpenseImportModalProps {
  open: boolean;
  onClose: () => void;
}

export const ExpenseImportModal: React.FC<ExpenseImportModalProps> = ({ open, onClose }) => {
  const { t } = useI18n();
  const { message } = AntdApp.useApp();
  const navigate = useNavigate();
  const qc = useQueryClient();

  const [step, setStep] = useState<0 | 1 | 2>(0);
  const [inputText, setInputText] = useState<string | null>(null);
  const csvText = inputText ?? t('expenses.import.sample');
  const [fileName, setFileName] = useState<string | null>(null);
  const [parseError, setParseError] = useState<string | null>(null);
  const [parsedRows, setParsedRows] = useState<ParsedImportRow[]>([]);
  // Stable per previewed batch so failed retries / duplicate clicks reuse backend batch idempotency
  const [batchKey, setBatchKey] = useState<string>(createBatchKey);
  const [serverRowErrors, setServerRowErrors] = useState<Map<number, string[]>>(() => new Map());
  const [serverErrorTraceId, setServerErrorTraceId] = useState<string | null>(null);
  const [enqueuedJobId, setEnqueuedJobId] = useState<string | null>(null);

  const resetModalState = () => {
    setStep(0);
    setInputText(null);
    setFileName(null);
    setParseError(null);
    setParsedRows([]);
    setBatchKey(createBatchKey());
    setServerRowErrors(new Map());
    setServerErrorTraceId(null);
    setEnqueuedJobId(null);
  };

  const handleClose = () => {
    resetModalState();
    onClose();
  };

  const importMutation = useMutation({
    mutationFn: ({ key, rows }: { key: string; rows: ExpenseImportRowInput[] }) =>
      expenseApi.importDrafts({ batchKey: key, rows }),
    onSuccess: async (res) => {
      setServerRowErrors(new Map());
      setServerErrorTraceId(null);
      setEnqueuedJobId(res.jobId);
      setStep(2);
      message.success(t('expenses.import.queued', { id: res.jobId.slice(0, 8) }));
      await qc.invalidateQueries({ queryKey: jobsKeys.all });
    },
    onError: (err) => {
      const rowErrs = extractServerRowErrors(err);
      setServerRowErrors(rowErrs);
      setServerErrorTraceId(err instanceof ApiError ? err.traceId ?? null : null);
    },
  });

  const handleFileLoad = async (file: File) => {
    const text = await file.text();
    setFileName(file.name);
    setInputText(text);
    setParseError(null);
    return false;
  };

  const handleGoPreview = () => {
    const { rows, globalError } = parseCsvRows(csvText);
    if (globalError) {
      setParseError(globalError);
      return;
    }
    setParseError(null);
    setServerRowErrors(new Map());
    setServerErrorTraceId(null);
    setInputText(csvText);
    setParsedRows(rows);
    setBatchKey(createBatchKey());
    setStep(1);
  };

  const validRowCount = useMemo(
    () => parsedRows.filter((row) => row.errorKeys.length === 0).length,
    [parsedRows],
  );
  const invalidRowCount = parsedRows.length - validRowCount;

  const handleConfirmEnqueue = () => {
    if (invalidRowCount > 0 || parsedRows.length === 0 || importMutation.isPending) return;
    setServerRowErrors(new Map());
    const rows: ExpenseImportRowInput[] = parsedRows.map((row) => ({
      rowNumber: row.rowNumber,
      currency: row.currency,
      amount: row.amount,
      reason: row.reason,
    }));
    importMutation.mutate({ key: batchKey, rows });
  };

  const previewColumns = useMemo<ColumnsType<ParsedImportRow>>(
    () => [
      { title: t('expenses.import.row'), dataIndex: 'rowNumber', key: 'rowNumber', width: 68 },
      { title: t('expenses.field.currency'), dataIndex: 'currencyRaw', key: 'currencyRaw', width: 100 },
      {
        title: t('expenses.import.amount'),
        dataIndex: 'amount',
        key: 'amount',
        width: 150,
        render: (val: string) => <Typography.Text code>{val || '-'}</Typography.Text>,
      },
      { title: t('expenses.field.reason'), dataIndex: 'reason', key: 'reason', ellipsis: true },
      {
        title: t('expenses.import.validation'),
        key: 'validation',
        width: 240,
        render: (_, record) => {
          const mergedErrors = [
            ...record.errorKeys.map((key) => t(key, { limit: MAX_REASON_LENGTH })),
            ...(serverRowErrors.get(record.rowNumber) ?? []),
          ];
          if (mergedErrors.length === 0) {
            return (
              <Tag icon={<CheckCircleOutlined />} color="success">
                {t('expenses.import.valid')}
              </Tag>
            );
          }
          return (
            <Space direction="vertical" size={2}>
              {mergedErrors.map((errText, idx) => (
                <Tag key={idx} icon={<CloseCircleOutlined />} color="error" style={{ whiteSpace: 'normal' }}>
                  {errText}
                </Tag>
              ))}
            </Space>
          );
        },
      },
    ],
    [serverRowErrors, t],
  );

  return (
    <Modal
      title={t('expenses.import.title')}
      open={open}
      width={780}
      onCancel={handleClose}
      destroyOnHidden
      footer={
        step === 0 ? (
          <Space>
            <Button onClick={handleClose}>{t('expenses.action.cancel')}</Button>
            <Button type="primary" onClick={handleGoPreview}>
              {t('expenses.import.next')}
            </Button>
          </Space>
        ) : step === 1 ? (
          <Space>
            <Button onClick={() => setStep(0)} disabled={importMutation.isPending}>
              {t('expenses.import.back')}
            </Button>
            <Button
              type="primary"
              disabled={invalidRowCount > 0 || parsedRows.length === 0}
              loading={importMutation.isPending}
              onClick={handleConfirmEnqueue}
            >
              {t('expenses.import.confirm')}
            </Button>
          </Space>
        ) : (
          <Space>
            <Button onClick={handleClose}>{t('expenses.action.close')}</Button>
            <Button
              type="primary"
              icon={<ScheduleOutlined />}
              onClick={() => {
                handleClose();
                navigate('/jobs');
              }}
            >
              {t('expenses.import.jobs')}
            </Button>
          </Space>
        )
      }
    >
      <div className="page-stack">
        <Steps
          size="small"
          current={step}
          items={[
            { title: t('expenses.import.inputStep') },
            { title: t('expenses.import.previewStep') },
            { title: t('expenses.import.jobStep') },
          ]}
        />

        {step === 0 && (
          <div className="page-stack">
            <Alert
              type="info"
              showIcon
              title={t('expenses.import.info')}
            />

            <Upload.Dragger
              accept=".csv,.txt,text/csv,text/plain"
              maxCount={1}
              showUploadList={false}
              beforeUpload={(file) => {
                void handleFileLoad(file);
                return false;
              }}
            >
              <p className="ant-upload-drag-icon">
                <InboxOutlined />
              </p>
              <p className="ant-upload-text">{t('expenses.import.drop')}</p>
              <p className="ant-upload-hint">
                {t('expenses.import.fileHint')}
              </p>
            </Upload.Dragger>

            {fileName && (
              <Typography.Text type="secondary">
                <UploadOutlined /> {t('expenses.import.fileLoaded', { name: fileName })}
              </Typography.Text>
            )}

            {parseError && <Alert type="error" showIcon title={parseError} />}

            <div>
              <Typography.Text strong style={{ display: 'block', marginBottom: 6 }}>
                <label htmlFor="expense-import-csv">{t('expenses.import.content')}</label>
              </Typography.Text>
              <Input.TextArea
                id="expense-import-csv"
                aria-label={t('expenses.import.content')}
                value={csvText}
                onChange={(e) => {
                  setInputText(e.target.value);
                  setParseError(null);
                }}
                autoSize={{ minRows: 6, maxRows: 12 }}
                placeholder={t('expenses.import.placeholder')}
              />
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                {t('expenses.import.format', { limit: MAX_IMPORT_ROWS })}
              </Typography.Text>
            </div>
          </div>
        )}

        {step === 1 && (
          <div className="page-stack">
            <Alert
              type={invalidRowCount > 0 ? 'error' : 'success'}
              showIcon
              title={
                invalidRowCount > 0
                  ? t('expenses.import.invalidSummary', {
                      invalid: invalidRowCount, total: parsedRows.length, valid: validRowCount,
                    })
                  : t('expenses.import.validSummary', { total: parsedRows.length, batchKey })
              }
            />
            {serverErrorTraceId && (
              <Alert
                type="error"
                showIcon
                message={t('errors.requestFailed')}
                description={t('errors.traceLabel', { traceId: serverErrorTraceId })}
              />
            )}

            <Table<ParsedImportRow>
              size="small"
              rowKey="rowNumber"
              columns={previewColumns}
              dataSource={parsedRows}
              pagination={{ pageSize: 8, showTotal: (total) => t('expenses.import.total', { total }) }}
              scroll={{ x: 640 }}
            />
          </div>
        )}

        {step === 2 && (
          <Result
            status="success"
            title={t('expenses.import.success')}
            subTitle={
              enqueuedJobId
                ? t('expenses.import.jobDetails', { id: enqueuedJobId, batchKey })
                : t('expenses.import.progress')
            }
          />
        )}
      </div>
    </Modal>
  );
};
