import type { FormInstance } from 'antd';
import { ApiError } from '@/api/client';
import { translate } from '@/shared/i18n';

export interface AppliedFormError {
  /** Non-field or fallback error banner message to render inline inside the form; null if already handled. */
  bannerMessage: string | null;
  code?: string;
  traceId?: string;
  hasFieldErrors: boolean;
}

/**
 * Formats an API error with optional error code and TraceId for inline Alert descriptions.
 */
export function formatApiErrorDescription(error: unknown, fallback?: string): string {
  const resolvedFallback = fallback ?? translate('errors.tryAgainLater');
  if (error instanceof ApiError) {
    const base = error.problem?.detail || error.problem?.title || error.message || resolvedFallback;
    const meta = [
      error.code ? translate('errors.codeLabel', { code: error.code }) : null,
      error.traceId ? translate('errors.traceLabel', { traceId: error.traceId }) : null,
    ].filter(Boolean);
    return meta.length > 0 ? `${base}（${meta.join(' · ')}）` : base;
  }
  return error instanceof Error && error.message ? error.message : resolvedFallback;
}

/**
 * Maps ASP.NET Core ProblemDetails field errors onto an Ant Design FormInstance.
 * Keeps field validation errors inside the form and avoids duplicating messages already shown globally.
 */
export function applyApiFormError<T extends object>(
  form: FormInstance<T>,
  error: unknown,
  options?: {
    validFields?: ReadonlySet<string>;
    fieldAlias?: Record<string, string>;
    fallbackMessage?: string;
    /** Force returning a banner message even when globalHandled is true (e.g. login page). */
    alwaysShowBanner?: boolean;
  },
): AppliedFormError {
  if (!(error instanceof ApiError)) {
    return {
      bannerMessage:
        options?.fallbackMessage ??
        (error instanceof Error ? error.message : translate('errors.operationFailed')),
      hasFieldErrors: false,
    };
  }

  const extraErrors: string[] = [];
  const mappedFields: { name: string; errors: string[] }[] = [];

  for (const [rawField, messages] of Object.entries(error.fieldErrors ?? {})) {
    if (!messages?.length) continue;
    const camel = rawField.charAt(0).toLowerCase() + rawField.slice(1);
    const targetName = options?.fieldAlias?.[camel] ?? options?.fieldAlias?.[rawField] ?? camel;
    if (!options?.validFields || options.validFields.has(targetName)) {
      mappedFields.push({ name: targetName, errors: messages });
    } else {
      extraErrors.push(...messages);
    }
  }

  if (mappedFields.length > 0) {
    form.setFields(
      mappedFields.map((item) => ({
        name: item.name as Parameters<FormInstance<T>['setFields']>[0][number]['name'],
        errors: item.errors,
      })),
    );
  }

  const hasFieldErrors = mappedFields.length > 0;
  if (error.globalHandled && !options?.alwaysShowBanner) {
    return {
      bannerMessage: extraErrors.length > 0 ? extraErrors.join('；') : null,
      code: error.code,
      traceId: error.traceId,
      hasFieldErrors,
    };
  }

  // When all validation errors mapped cleanly to form fields, keep them in-field without a redundant top banner.
  if (hasFieldErrors && extraErrors.length === 0 && error.category === 'validation' && !options?.alwaysShowBanner) {
    return {
      bannerMessage: null,
      code: error.code,
      traceId: error.traceId,
      hasFieldErrors: true,
    };
  }

  const bannerMessage =
    extraErrors.join('；') ||
    error.problem?.detail ||
    error.problem?.title ||
    error.message ||
    options?.fallbackMessage ||
    translate('errors.operationFailed');

  return {
    bannerMessage,
    code: error.code,
    traceId: error.traceId,
    hasFieldErrors,
  };
}
