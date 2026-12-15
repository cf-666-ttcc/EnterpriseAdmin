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
import { useNavigate } from 'react-router-dom';
import { ApiError } from '@/api/client';
import type { CurrencyCode } from '@/api/types';
import { isValidDecimalAmount } from '@/shared/format';
import { formatApiErrorDescription } from '@/shared/formErrors';
import { jobsKeys } from '@/features/jobs/queryKeys';
import { expenseApi } from './api';
import type { ExpenseImportRowInput } from './types';

const VALID_CURRENCIES = new Set<CurrencyCode>(['CNY', 'USD', 'EUR']);
const MAX_IMPORT_ROWS = 500;
const MAX_REASON_LENGTH = 900;
const DEFAULT_IMPORT_SAMPLE = 'CNY,120.00,差旅交通费\nCNY,350.50,客户接待餐费';

interface ParsedImportRow {
  rowNumber: number;
  currencyRaw: string;
  currency: CurrencyCode;
  amount: string;
  reason: string;
  errors: string[];
}

function isHeaderLine(line: string): boolean {
  const parts = line.split(',').map((p) => p.trim().toLowerCase());
  if (parts.length < 3) return false;
  const [c0, c1, c2] = parts;
  return (
    (c0 === 'currency' || c0 === '币种') &&
    (c1 === 'amount' || c1 === '金额') &&
    (c2 === 'reason' || c2 === '事由' || c2 === '申请事由')
  );
}

function parseCsvRows(csv: string): { rows: ParsedImportRow[]; globalError?: string } {
  const rawLines = csv
    .replace(/^\uFEFF/, '')
    .split(/\r?\n/)
    .map((line) => line.trim())
    .filter(Boolean);

  if (rawLines.length === 0) {
    return { rows: [], globalError: '请上传 CSV 文件或输入至少一行导入数据' };
  }

  const dataLines = isHeaderLine(rawLines[0]!) ? rawLines.slice(1) : rawLines;
  if (dataLines.length === 0) {
    return { rows: [], globalError: '仅检测到表头，请补充至少一行数据记录' };
  }

  if (dataLines.length > MAX_IMPORT_ROWS) {
    return {
      rows: [],
      globalError: `单次导入最多支持 ${MAX_IMPORT_ROWS} 行，当前共 ${dataLines.length} 行`,
    };
  }

  const rows: ParsedImportRow[] = dataLines.map((line, index) => {
    const rowNumber = index + 1;
    const parts = line.split(',').map((p) => p.trim());
    const currencyRaw = (parts[0] ?? '').toUpperCase();
    const amount = parts[1] ?? '';
    const reason = parts.slice(2).join(',').trim();
    const errors: string[] = [];

    if (!VALID_CURRENCIES.has(currencyRaw as CurrencyCode)) {
      errors.push('币种仅支持 CNY / USD / EUR');
    }
    if (!isValidDecimalAmount(amount)) {
      errors.push('金额须为大于 0 且最多 2 位小数的十进制字符串');
    }
    if (reason.length < 2) {
      errors.push('事由至少 2 个字符');
    } else if (reason.length > MAX_REASON_LENGTH) {
      errors.push(`事由不能超过 ${MAX_REASON_LENGTH} 个字符`);
    }

    return {
      rowNumber,
      currencyRaw: currencyRaw || '-',
      currency: (VALID_CURRENCIES.has(currencyRaw as CurrencyCode) ? currencyRaw : 'CNY') as CurrencyCode,
      amount,
      reason,
      errors,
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
  const { message } = AntdApp.useApp();
  const navigate = useNavigate();
  const qc = useQueryClient();

  const [step, setStep] = useState<0 | 1 | 2>(0);
  const [csvText, setCsvText] = useState(DEFAULT_IMPORT_SAMPLE);
  const [fileName, setFileName] = useState<string | null>(null);
  const [parseError, setParseError] = useState<string | null>(null);
  const [parsedRows, setParsedRows] = useState<ParsedImportRow[]>([]);
  // Stable per previewed batch so failed retries / duplicate clicks reuse backend batch idempotency
  const [batchKey, setBatchKey] = useState<string>(createBatchKey);
  const [serverError, setServerError] = useState<string | null>(null);
  const [serverRowErrors, setServerRowErrors] = useState<Map<number, string[]>>(() => new Map());
  const [enqueuedJobId, setEnqueuedJobId] = useState<string | null>(null);

  const resetModalState = () => {
    setStep(0);
    setCsvText(DEFAULT_IMPORT_SAMPLE);
    setFileName(null);
    setParseError(null);
    setParsedRows([]);
    setBatchKey(createBatchKey());
    setServerError(null);
    setServerRowErrors(new Map());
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
      setServerError(null);
      setServerRowErrors(new Map());
      setEnqueuedJobId(res.jobId);
      setStep(2);
      message.success(`草稿导入任务已入队（任务编号：${res.jobId.slice(0, 8)}）`);
      await qc.invalidateQueries({ queryKey: jobsKeys.all });
    },
    onError: (err) => {
      const rowErrs = extractServerRowErrors(err);
      setServerRowErrors(rowErrs);
      setServerError(formatApiErrorDescription(err, '导入任务提交失败，请检查数据后重试'));
    },
  });

  const handleFileLoad = async (file: File) => {
    const text = await file.text();
    setFileName(file.name);
    setCsvText(text);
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
    setServerError(null);
    setServerRowErrors(new Map());
    setParsedRows(rows);
    setBatchKey(createBatchKey());
    setStep(1);
  };

  const validRowCount = useMemo(
    () => parsedRows.filter((row) => row.errors.length === 0).length,
    [parsedRows],
  );
  const invalidRowCount = parsedRows.length - validRowCount;

  const handleConfirmEnqueue = () => {
    if (invalidRowCount > 0 || parsedRows.length === 0 || importMutation.isPending) return;
    setServerError(null);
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
      { title: '行号', dataIndex: 'rowNumber', key: 'rowNumber', width: 68 },
      { title: '币种', dataIndex: 'currencyRaw', key: 'currencyRaw', width: 80 },
      {
        title: '金额（原始字符串）',
        dataIndex: 'amount',
        key: 'amount',
        width: 150,
        render: (val: string) => <Typography.Text code>{val || '-'}</Typography.Text>,
      },
      { title: '申请事由', dataIndex: 'reason', key: 'reason', ellipsis: true },
      {
        title: '校验结果',
        key: 'validation',
        width: 240,
        render: (_, record) => {
          const mergedErrors = [...record.errors, ...(serverRowErrors.get(record.rowNumber) ?? [])];
          if (mergedErrors.length === 0) {
            return (
              <Tag icon={<CheckCircleOutlined />} color="success">
                通过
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
    [serverRowErrors],
  );

  return (
    <Modal
      title="批量导入费用草稿"
      open={open}
      width={780}
      onCancel={handleClose}
      destroyOnHidden
      footer={
        step === 0 ? (
          <Space>
            <Button onClick={handleClose}>取消</Button>
            <Button type="primary" onClick={handleGoPreview}>
              下一步：预览与校验
            </Button>
          </Space>
        ) : step === 1 ? (
          <Space>
            <Button onClick={() => setStep(0)} disabled={importMutation.isPending}>
              返回修改
            </Button>
            <Button
              type="primary"
              disabled={invalidRowCount > 0 || parsedRows.length === 0}
              loading={importMutation.isPending}
              onClick={handleConfirmEnqueue}
            >
              确认入队导入
            </Button>
          </Space>
        ) : (
          <Space>
            <Button onClick={handleClose}>关闭</Button>
            <Button
              type="primary"
              icon={<ScheduleOutlined />}
              onClick={() => {
                handleClose();
                navigate('/jobs');
              }}
            >
              前往任务中心查看任务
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
            { title: '选择文件或粘贴' },
            { title: '预览及错误行' },
            { title: '确认入队与查看任务' },
          ]}
        />

        {step === 0 && (
          <div className="page-stack">
            <Alert
              type="info"
              showIcon
              title="仅导入本人的费用草稿；系统保留十进制金额字符串并按批次（batchKey）与行号幂等去重。"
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
              <p className="ant-upload-text">点击或拖拽 CSV 文件到此区域</p>
              <p className="ant-upload-hint">
                支持 UTF-8 CSV/文本文件（可选表头：币种,金额,事由），或直接在下方粘贴内容
              </p>
            </Upload.Dragger>

            {fileName && (
              <Typography.Text type="secondary">
                <UploadOutlined /> 已载入文件：{fileName}
              </Typography.Text>
            )}

            {parseError && <Alert type="error" showIcon title={parseError} />}

            <div>
              <Typography.Text strong style={{ display: 'block', marginBottom: 6 }}>
                <label htmlFor="expense-import-csv">导入内容</label>
              </Typography.Text>
              <Input.TextArea
                id="expense-import-csv"
                aria-label="导入内容"
                value={csvText}
                onChange={(e) => {
                  setCsvText(e.target.value);
                  setParseError(null);
                }}
                autoSize={{ minRows: 6, maxRows: 12 }}
                placeholder="每行一条记录：币种(CNY/USD/EUR),金额(最多2位小数),事由"
              />
              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                每行一条记录，依次填写币种（CNY / USD / EUR）、金额（原始十进制字符串）、事由，用英文逗号分隔；单次最多 500 行。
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
                  ? `检测到 ${invalidRowCount} 行错误（共 ${parsedRows.length} 行，通过 ${validRowCount} 行），请返回修正后再提交`
                  : `校验通过：共 ${parsedRows.length} 行有效草稿待入队（批次号：${batchKey}）`
              }
            />

            {serverError && (
              <Alert
                type="error"
                showIcon
                title="服务端校验或入队失败"
                description={serverError}
              />
            )}

            <Table<ParsedImportRow>
              size="small"
              rowKey="rowNumber"
              columns={previewColumns}
              dataSource={parsedRows}
              pagination={{ pageSize: 8, showTotal: (total) => `共 ${total} 行` }}
              scroll={{ x: 640 }}
            />
          </div>
        )}

        {step === 2 && (
          <Result
            status="success"
            title="费用草稿导入任务已入队"
            subTitle={
              enqueuedJobId
                ? `任务编号：${enqueuedJobId} · 批次号：${batchKey}。后台任务完成后可在费用申请列表查看新草稿。`
                : '任务已入队，请前往任务中心查看执行进度。'
            }
          />
        )}
      </div>
    </Modal>
  );
};
