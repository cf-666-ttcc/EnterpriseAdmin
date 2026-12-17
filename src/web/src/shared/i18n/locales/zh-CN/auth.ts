import type { LocaleMessages } from '../../types';

const messages: LocaleMessages = {
  'auth.loginSubtitle': '请使用企业账号登录',
  'auth.loginSubmit': '登录',
  'auth.userName': '用户名',
  'auth.userNamePlaceholder': '请输入用户名',
  'auth.userNameRequired': '请输入用户名',
  'auth.password': '密码',
  'auth.passwordPlaceholder': '请输入密码',
  'auth.passwordRequired': '请输入密码',
  'auth.loginInvalidCredentials': '用户名或密码错误',
  'auth.loginRateLimited': '登录尝试过于频繁，{wait}',
  'auth.waitSeconds': '请在 {seconds} 秒后重试',
  'auth.waitLater': '请稍后再试',
  'auth.changePasswordTitle': '修改密码',
  'auth.changePasswordConfirm': '确认修改',
  'auth.changePasswordSuccess': '密码修改成功，请使用新密码重新登录',
  'auth.currentPassword': '当前密码',
  'auth.currentPasswordRequired': '请输入当前密码',
  'auth.newPassword': '新密码',
  'auth.newPasswordRequired': '请输入新密码',
  'auth.newPasswordExtra': '至少 8 位，需同时包含大写字母、小写字母与数字',
  'auth.confirmPassword': '确认新密码',
  'auth.confirmPasswordRequired': '请再次输入新密码',
  'auth.confirmPasswordMismatch': '两次输入的新密码不一致',
  'auth.sessionExpired': '登录会话已过期或已失效，请重新登录',
};

export default messages;
