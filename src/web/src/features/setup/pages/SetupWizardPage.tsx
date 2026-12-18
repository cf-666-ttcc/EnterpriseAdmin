import React, { useMemo, useState } from 'react';
import {
  Alert,
  Button,
  Card,
  Checkbox,
  ColorPicker,
  Descriptions,
  Form,
  Input,
  Result,
  Select,
  Space,
  Spin,
  Steps,
  Tag,
  Typography,
} from 'antd';
import {
  CheckCircleOutlined,
  CloseCircleOutlined,
  ReloadOutlined,
  RocketOutlined,
} from '@ant-design/icons';
import { useMutation, useQuery } from '@tanstack/react-query';
import { useNavigate } from 'react-router-dom';
import { useSiteBrand } from '@/app/providers/BrandContext';
import { useI18n } from '@/shared/i18n';
import { getLocaleOptions, getTimezoneOptions } from '@/shared/utils/format';
import { formatApiErrorDescription } from '@/shared/utils/formErrors';
import { setupApi } from '../api';
import type { CompleteSetupResultDto } from '../types';

interface SetupFormValues {
  rootDepartmentCode: string;
  rootDepartmentName: string;
  adminUserName: string;
  adminDisplayName: string;
  adminEmail: string;
  adminPassword: string;
  confirmPassword: string;
  siteName: string;
  primaryColor: string;
  defaultLocale: string;
  defaultTimezone: string;
}

const COLOR_PRESETS = ['#1890ff', '#1677ff', '#00b96b', '#722ed1', '#fa541c', '#13c2c2'];

export const SetupWizardPage: React.FC = () => {
  const { t } = useI18n();
  const navigate = useNavigate();
  const { setupStatus, refreshBrand, refreshSetupStatus } = useSiteBrand();
  const [form] = Form.useForm<SetupFormValues>();

  const [step, setStep] = useState(0);
  const [setupToken, setSetupToken] = useState('');
  const [submittedToken, setSubmittedToken] = useState<string | undefined>(undefined);
  const [selectedModulesOverride, setSelectedModulesOverride] = useState<string[] | null>(null);
  const [submitError, setSubmitError] = useState<string | null>(null);
  const [completed, setCompleted] = useState<CompleteSetupResultDto | null>(null);

  const requiresToken = Boolean(setupStatus?.requiresSetupToken);

  const preflightQuery = useQuery({
    queryKey: ['setup', 'preflight', submittedToken ?? ''],
    enabled: !requiresToken || Boolean(submittedToken),
    retry: false,
    queryFn: ({ signal }) => setupApi.preflight(submittedToken, signal),
  });

  const preflight = preflightQuery.data ?? null;
  const preflightLoading = preflightQuery.isFetching;
  const preflightError = preflightQuery.isError
    ? formatApiErrorDescription(preflightQuery.error, t('shell.setupPreflightFailed'))
    : null;

  const selectedModules = useMemo(
    () =>
      selectedModulesOverride ??
      (preflight?.optionalModules.filter((m) => m.defaultEnabled).map((m) => m.key) ?? []),
    [preflight, selectedModulesOverride],
  );

  const handleRunPreflight = () => {
    const trimmed = setupToken.trim() || undefined;
    if (requiresToken) {
      if (trimmed === submittedToken) {
        void preflightQuery.refetch();
      } else {
        setSubmittedToken(trimmed);
      }
      return;
    }
    void preflightQuery.refetch();
  };

  const preflightPassed = Boolean(
    preflight &&
      preflight.databaseConnected &&
      preflight.pendingMigrationsCount === 0 &&
      preflight.storageWritable &&
      preflight.dataProtectionConfigured,
  );

  const optionalByKey = useMemo(
    () => new Map((preflight?.optionalModules ?? []).map((m) => [m.key, m])),
    [preflight],
  );

  const toggleModule = (key: string, checked: boolean) => {
    setSelectedModulesOverride((prev) => {
      const base = prev ?? selectedModules;
      const next = new Set(base);
      if (checked) {
        const addWithDeps = (k: string) => {
          next.add(k);
          const mod = optionalByKey.get(k);
          for (const dep of mod?.dependencies ?? []) {
            if (optionalByKey.has(dep) && !next.has(dep)) {
              addWithDeps(dep);
            }
          }
        };
        addWithDeps(key);
      } else {
        const removeWithDependents = (k: string) => {
          next.delete(k);
          for (const mod of optionalByKey.values()) {
            if (mod.dependencies.includes(k) && next.has(mod.key)) {
              removeWithDependents(mod.key);
            }
          }
        };
        removeWithDependents(key);
      }
      return Array.from(next);
    });
  };

  const completeMutation = useMutation({
    mutationFn: async () => {
      const vals = form.getFieldsValue(true) as SetupFormValues;
      return setupApi.complete(
        {
          rootDepartmentCode: vals.rootDepartmentCode,
          rootDepartmentName: vals.rootDepartmentName,
          adminUserName: vals.adminUserName,
          adminDisplayName: vals.adminDisplayName,
          adminEmail: vals.adminEmail,
          adminPassword: vals.adminPassword,
          siteName: vals.siteName,
          primaryColor: vals.primaryColor,
          defaultLocale: vals.defaultLocale,
          defaultTimezone: vals.defaultTimezone,
          enabledOptionalModuleKeys: selectedModules,
        },
        setupToken.trim() || undefined,
      );
    },
    onSuccess: (res) => {
      setSubmitError(null);
      setCompleted(res);
    },
    onError: (err) => {
      setSubmitError(formatApiErrorDescription(err, t('shell.setupCompleteFailed')));
    },
  });

  const handleNext = async () => {
    if (step === 1) {
      await form.validateFields([
        'rootDepartmentCode',
        'rootDepartmentName',
        'adminUserName',
        'adminDisplayName',
        'adminEmail',
        'adminPassword',
        'confirmPassword',
      ]);
    } else if (step === 2) {
      await form.validateFields(['siteName', 'primaryColor', 'defaultLocale', 'defaultTimezone']);
    }
    setStep((s) => s + 1);
  };

  const handleGoLogin = async () => {
    await Promise.all([refreshSetupStatus(), refreshBrand()]);
    navigate('/login', { replace: true });
  };

  const watchedColor = Form.useWatch('primaryColor', form) || '#1890ff';

  const renderCheckTag = (ok: boolean, okText?: string, failText?: string) => (
    <Tag icon={ok ? <CheckCircleOutlined /> : <CloseCircleOutlined />} color={ok ? 'success' : 'error'}>
      {ok ? (okText ?? t('shell.setupCheckPass')) : (failText ?? t('shell.setupCheckFail'))}
    </Tag>
  );

  return (
    <div
      style={{
        minHeight: '100vh',
        display: 'flex',
        justifyContent: 'center',
        alignItems: 'flex-start',
        padding: '40px 16px',
      }}
    >
      <Card style={{ width: '100%', maxWidth: 820 }}>
        <Space orientation="vertical" size="large" style={{ width: '100%' }}>
          <div>
            <Space align="center" wrap>
              <RocketOutlined style={{ fontSize: 22 }} />
              <Typography.Title level={3} style={{ margin: 0 }}>
                {t('shell.setupTitle')}
              </Typography.Title>
              {setupStatus?.edition && (
                <Tag color="blue">{t('shell.setupEditionTag', { edition: setupStatus.edition })}</Tag>
              )}
            </Space>
            <Typography.Paragraph type="secondary" style={{ marginTop: 8, marginBottom: 0 }}>
              {t('shell.setupSubtitle')}
            </Typography.Paragraph>
          </div>

          {completed ? (
            <Result
              status="success"
              title={t('shell.setupSuccessTitle')}
              subTitle={t('shell.setupSuccessSubTitle', {
                admin: completed.adminUserName,
                menus: completed.initializedMenusCount,
                modules: completed.enabledModules.length,
              })}
              extra={
                <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
                  {requiresToken && (
                    <Alert type="warning" showIcon title={t('shell.setupTokenRemoveWarning')} />
                  )}
                  <Button type="primary" size="large" onClick={() => void handleGoLogin()}>
                    {t('shell.setupGoLogin')}
                  </Button>
                </Space>
              }
            />
          ) : (
            <>
              <Steps
                current={step}
                items={[
                  { title: t('shell.setupStepPreflight') },
                  { title: t('shell.setupStepAdmin') },
                  { title: t('shell.setupStepSite') },
                  { title: t('shell.setupStepModules') },
                ]}
              />

              <Form<SetupFormValues>
                form={form}
                layout="vertical"
                initialValues={{
                  rootDepartmentCode: 'HQ',
                  rootDepartmentName: t('shell.setupRootDeptDefaultName'),
                  adminUserName: 'admin',
                  adminDisplayName: t('shell.setupAdminDisplayDefault'),
                  siteName: t('shell.defaultSiteName'),
                  primaryColor: '#1890ff',
                  defaultLocale: 'zh-CN',
                  defaultTimezone: 'Asia/Shanghai',
                }}
              >
                {step === 0 && (
                  <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
                    {requiresToken && (
                      <>
                        <Alert type="info" showIcon title={t('shell.setupTokenPrompt')} />
                        <Space.Compact style={{ width: '100%' }}>
                          <Input.Password
                            value={setupToken}
                            onChange={(e) => setSetupToken(e.target.value)}
                            placeholder={t('shell.setupTokenPlaceholder')}
                            aria-label={t('shell.setupTokenLabel')}
                          />
                          <Button
                            type="primary"
                            loading={preflightLoading}
                            onClick={handleRunPreflight}
                          >
                            {t('shell.setupTokenVerify')}
                          </Button>
                        </Space.Compact>
                      </>
                    )}

                    {preflightError && <Alert type="error" showIcon title={preflightError} />}

                    {preflightLoading && (
                      <div style={{ textAlign: 'center', padding: 24 }}>
                        <Spin />
                      </div>
                    )}

                    {preflight && (
                      <>
                        <Descriptions bordered column={1} size="small">
                          <Descriptions.Item label={t('shell.setupCheckDb')}>
                            {renderCheckTag(preflight.databaseConnected)}
                          </Descriptions.Item>
                          <Descriptions.Item label={t('shell.setupCheckMigrations')}>
                            {renderCheckTag(
                              preflight.pendingMigrationsCount === 0,
                              t('shell.setupCheckNoPendingMigrations'),
                              t('shell.setupCheckPendingMigrations', {
                                count: preflight.pendingMigrationsCount,
                              }),
                            )}
                          </Descriptions.Item>
                          <Descriptions.Item label={t('shell.setupCheckStorage')}>
                            {renderCheckTag(preflight.storageWritable)}
                          </Descriptions.Item>
                          <Descriptions.Item label={t('shell.setupCheckDataProtection')}>
                            {renderCheckTag(preflight.dataProtectionConfigured)}
                          </Descriptions.Item>
                        </Descriptions>

                        {!preflightPassed && (
                          <Alert type="error" showIcon title={t('shell.setupPreflightBlocked')} />
                        )}

                        <Button
                          icon={<ReloadOutlined />}
                          loading={preflightLoading}
                          onClick={handleRunPreflight}
                        >
                          {t('shell.setupPreflightRetry')}
                        </Button>
                      </>
                    )}
                  </Space>
                )}

                <div style={{ display: step === 1 ? 'block' : 'none' }}>
                  <Form.Item
                    label={t('shell.setupRootDeptCode')}
                    name="rootDepartmentCode"
                    rules={[{ required: true, message: t('shell.setupRootDeptCodeRequired') }]}
                  >
                    <Input maxLength={32} />
                  </Form.Item>
                  <Form.Item
                    label={t('shell.setupRootDeptName')}
                    name="rootDepartmentName"
                    rules={[{ required: true, message: t('shell.setupRootDeptNameRequired') }]}
                  >
                    <Input maxLength={100} />
                  </Form.Item>
                  <Form.Item
                    label={t('shell.setupAdminUserName')}
                    name="adminUserName"
                    rules={[{ required: true, message: t('shell.setupAdminUserNameRequired') }]}
                  >
                    <Input maxLength={64} />
                  </Form.Item>
                  <Form.Item
                    label={t('shell.setupAdminDisplayName')}
                    name="adminDisplayName"
                    rules={[{ required: true, message: t('shell.setupAdminDisplayNameRequired') }]}
                  >
                    <Input maxLength={100} />
                  </Form.Item>
                  <Form.Item
                    label={t('shell.setupAdminEmail')}
                    name="adminEmail"
                    rules={[
                      { required: true, message: t('shell.setupAdminEmailRequired') },
                      { type: 'email', message: t('shell.setupAdminEmailRequired') },
                    ]}
                  >
                    <Input maxLength={200} />
                  </Form.Item>
                  <Form.Item
                    label={t('shell.setupAdminPassword')}
                    name="adminPassword"
                    rules={[
                      { required: true, message: t('shell.setupAdminPasswordRequired') },
                      { min: 8, message: t('shell.setupAdminPasswordRequired') },
                    ]}
                  >
                    <Input.Password maxLength={128} />
                  </Form.Item>
                  <Form.Item
                    label={t('shell.setupAdminConfirmPassword')}
                    name="confirmPassword"
                    dependencies={['adminPassword']}
                    rules={[
                      { required: true, message: t('shell.setupAdminConfirmRequired') },
                      ({ getFieldValue }) => ({
                        validator(_, val) {
                          if (!val || getFieldValue('adminPassword') === val) {
                            return Promise.resolve();
                          }
                          return Promise.reject(new Error(t('shell.setupAdminPasswordMismatch')));
                        },
                      }),
                    ]}
                  >
                    <Input.Password maxLength={128} />
                  </Form.Item>
                </div>

                <div style={{ display: step === 2 ? 'block' : 'none' }}>
                  <Form.Item
                    label={t('shell.setupSiteName')}
                    name="siteName"
                    rules={[{ required: true, message: t('shell.setupSiteNameRequired') }]}
                  >
                    <Input maxLength={60} />
                  </Form.Item>
                  <Form.Item label={t('shell.setupPrimaryColor')} name="primaryColor">
                    <Space align="center">
                      <ColorPicker
                        value={watchedColor}
                        presets={[{ label: t('shell.setupPrimaryColor'), colors: COLOR_PRESETS }]}
                        onChange={(_, hex) => form.setFieldValue('primaryColor', hex)}
                      />
                      <Input
                        style={{ width: 140 }}
                        value={watchedColor}
                        onChange={(e) => form.setFieldValue('primaryColor', e.target.value)}
                      />
                    </Space>
                  </Form.Item>
                  <Form.Item label={t('shell.setupDefaultLocale')} name="defaultLocale">
                    <Select options={getLocaleOptions(t)} />
                  </Form.Item>
                  <Form.Item label={t('shell.setupDefaultTimezone')} name="defaultTimezone">
                    <Select showSearch options={getTimezoneOptions(t)} />
                  </Form.Item>
                </div>

                {step === 3 && (
                  <Space orientation="vertical" size="middle" style={{ width: '100%' }}>
                    <Alert type="info" showIcon title={t('shell.setupModulesIntro')} />
                    {submitError && <Alert type="error" showIcon title={submitError} />}
                    <Space orientation="vertical" size="small" style={{ width: '100%' }}>
                      {(preflight?.optionalModules ?? []).map((mod) => (
                        <Card key={mod.key} size="small">
                          <Space align="center" style={{ width: '100%', justifyContent: 'space-between' }} wrap>
                            <Checkbox
                              checked={selectedModules.includes(mod.key)}
                              onChange={(e) => toggleModule(mod.key, e.target.checked)}
                            >
                              <Space size={8}>
                                <Typography.Text strong>{mod.displayName}</Typography.Text>
                                <Tag>{mod.key}</Tag>
                              </Space>
                            </Checkbox>
                            {mod.dependencies.length > 0 && (
                              <Typography.Text type="secondary" style={{ fontSize: 12 }}>
                                {t('shell.setupModuleDependencies', {
                                  deps: mod.dependencies.join(', '),
                                })}
                              </Typography.Text>
                            )}
                          </Space>
                        </Card>
                      ))}
                    </Space>
                  </Space>
                )}
              </Form>

              <Space style={{ width: '100%', justifyContent: 'space-between' }}>
                <div>
                  {step > 0 && (
                    <Button onClick={() => setStep((s) => s - 1)} disabled={completeMutation.isPending}>
                      {t('shell.setupPrev')}
                    </Button>
                  )}
                </div>
                <div>
                  {step < 3 ? (
                    <Button
                      type="primary"
                      disabled={step === 0 && !preflightPassed}
                      onClick={() => void handleNext()}
                    >
                      {t('shell.setupNext')}
                    </Button>
                  ) : (
                    <Button
                      type="primary"
                      loading={completeMutation.isPending}
                      onClick={() => completeMutation.mutate()}
                    >
                      {t('shell.setupSubmit')}
                    </Button>
                  )}
                </div>
              </Space>
            </>
          )}
        </Space>
      </Card>
    </div>
  );
};
