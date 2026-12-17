import type { LocaleMessages } from '../../types';

const messages: LocaleMessages = {
  'audit.title': '审计日志（只读）',
  'audit.subtitle': '记录关键安全与业务流转事件；支持动作包含匹配、TraceId 精确匹配及 UTC 时间范围查询（单次上限 90 天）',
  'audit.loadError': '审计日志加载失败',
  'audit.tableTitle': '审计记录',
  'audit.empty': '暂无审计记录',
  'audit.total': '共 {total} 条审计记录',
  'audit.colTime': '发生时间',
  'audit.colActor': '操作者',
  'audit.actorSystem': '系统/匿名',
  'audit.actorSystemShort': '系统',
  'audit.colAction': '动作',
  'audit.actionPlaceholder': '按动作过滤（如 users.update）',
  'audit.colResource': '对象',
  'audit.colOutcome': '结果',
  'audit.tracePlaceholder': '按 TraceId 精准检索',
  'audit.colTimeRange': '时间范围（UTC 精度）',
  'audit.rangeStart': '开始时间',
  'audit.rangeEnd': '结束时间',
  'audit.detailTitle': '审计事件详情',
  'audit.detailId': '事件 ID',
  'audit.detailRawUtc': 'UTC 原始时间',
  'audit.detailResourceType': '资源类型',
  'audit.detailResourceId': '资源 ID',
  'audit.detailMetadata': '脱敏变更详情',
};

export default messages;
