import type { LocaleMessages } from '../../types';

const messages: LocaleMessages = {
  'errors.requestAborted': '请求已取消',
  'errors.requestFailed': '请求失败',
  'errors.requestFailedStatus': '请求失败 ({status})',
  'errors.csrfNetworkError': '网络连接异常，获取安全令牌失败',
  'errors.csrfFailed': '获取安全令牌失败',
  'errors.networkError': '网络连接异常，请检查网络后重试',
  'errors.downloadNetworkError': '网络连接异常，下载失败',
  'errors.downloadFailedStatus': '下载失败 ({status})',
  'errors.tryAgainLater': '请稍后重试',
  'errors.operationFailed': '操作失败，请稍后重试',
  'errors.codeLabel': '错误码：{code}',
  'errors.traceLabel': '追踪编号：{traceId}',
  'errors.traceParen': '（追踪编号：{traceId}）',
  'errors.forbiddenDefault': '您没有执行此操作的权限',
  'errors.moduleDisabledToast': '该功能所属模块当前已停用，导航菜单已自动刷新',
  'errors.moduleDrainingToast': '该模块正在排空停用中，暂不接受新写入操作',
  'errors.notFoundDefault': '目标资源不存在或无权访问',
  'errors.conflictTitle': '数据状态已变更',
  'errors.conflictDefault': '当前记录可能已被其他用户修改，请刷新页面获取最新状态后再操作。',
  'errors.rateLimited': '请求过于频繁，{wait}',
  'errors.serverErrorTitle': '系统发生异常',
  'errors.serverErrorDefault': '服务暂时不可用，请联系管理员',
  'errors.passwordMinLength': '密码长度至少为 8 位',
  'errors.passwordComplexity': '密码必须同时包含大写字母、小写字母和数字',
};

export default messages;
