import type { LocaleMessages } from '../../types';

const messages: LocaleMessages = {
  'errors.requestAborted': 'Request was cancelled',
  'errors.requestFailed': 'Request failed',
  'errors.requestFailedStatus': 'Request failed ({status})',
  'errors.csrfNetworkError': 'Network error while fetching security token',
  'errors.csrfFailed': 'Failed to fetch security token',
  'errors.networkError': 'Network connection error. Please check your connection and retry.',
  'errors.downloadNetworkError': 'Network error while downloading file',
  'errors.downloadFailedStatus': 'Download failed ({status})',
  'errors.tryAgainLater': 'Please try again later',
  'errors.operationFailed': 'Operation failed. Please try again later.',
  'errors.codeLabel': 'Code: {code}',
  'errors.traceLabel': 'Trace ID: {traceId}',
  'errors.traceParen': ' (Trace ID: {traceId})',
  'errors.forbiddenDefault': 'You do not have permission to perform this action',
  'errors.moduleDisabledToast': 'This module is currently disabled. Navigation has been refreshed.',
  'errors.moduleDrainingToast': 'This module is draining before shutdown and cannot accept new writes.',
  'errors.notFoundDefault': 'Target resource does not exist or is inaccessible',
  'errors.conflictTitle': 'Data Version Conflict',
  'errors.conflictDefault': 'This record may have been modified by another session. Reload to get the latest state.',
  'errors.rateLimited': 'Too many requests. {wait}',
  'errors.serverErrorTitle': 'System Error',
  'errors.serverErrorDefault': 'Service is temporarily unavailable. Contact an administrator.',
  'errors.passwordMinLength': 'Password must be at least 8 characters long',
  'errors.passwordComplexity': 'Password must include uppercase, lowercase, and a digit',
};

export default messages;
