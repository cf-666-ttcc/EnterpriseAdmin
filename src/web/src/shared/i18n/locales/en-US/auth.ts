import type { LocaleMessages } from '../../types';

const messages: LocaleMessages = {
  'auth.loginSubtitle': 'Sign in with your enterprise account',
  'auth.loginSubmit': 'Sign In',
  'auth.userName': 'Username',
  'auth.userNamePlaceholder': 'Enter username',
  'auth.userNameRequired': 'Please enter your username',
  'auth.password': 'Password',
  'auth.passwordPlaceholder': 'Enter password',
  'auth.passwordRequired': 'Please enter your password',
  'auth.loginInvalidCredentials': 'Invalid username or password',
  'auth.loginRateLimited': 'Too many login attempts. {wait}',
  'auth.waitSeconds': 'Please try again in {seconds} seconds',
  'auth.waitLater': 'Please try again later',
  'auth.changePasswordTitle': 'Change Password',
  'auth.changePasswordConfirm': 'Update Password',
  'auth.changePasswordSuccess': 'Password changed successfully. Please sign in with your new password.',
  'auth.currentPassword': 'Current Password',
  'auth.currentPasswordRequired': 'Please enter your current password',
  'auth.newPassword': 'New Password',
  'auth.newPasswordRequired': 'Please enter a new password',
  'auth.newPasswordExtra': 'At least 8 characters with uppercase, lowercase, and a digit',
  'auth.confirmPassword': 'Confirm New Password',
  'auth.confirmPasswordRequired': 'Please confirm your new password',
  'auth.confirmPasswordMismatch': 'The two passwords do not match',
  'auth.sessionExpired': 'Your session has expired or been revoked. Please sign in again.',
};

export default messages;
