import type { AppLocale } from './types';

export interface BuiltInMenuLabel {
  zh: string;
  en: string;
}

/**
 * Default zh-CN / en-US display names for built-in menu & directory codes.
 * When an administrator renames a menu in the database (so `dbTitle !== entry.zh`),
 * the custom administrator name is preserved across locales (F07 + F08).
 */
export const BUILT_IN_MENU_LABELS: Record<string, BuiltInMenuLabel> = {
  'menu.dashboard': { zh: '工作台', en: 'Workbench' },
  'menu.profile': { zh: '个人中心', en: 'Personal Center' },
  'menu.notifications': { zh: '站内通知', en: 'Notifications' },
  'menu.jobs': { zh: '任务中心', en: 'Jobs Center' },
  'menu.files': { zh: '我的文件', en: 'My Files' },
  'dir.organization': { zh: '组织架构', en: 'Organization' },
  'menu.departments': { zh: '部门管理', en: 'Departments' },
  'menu.positions': { zh: '岗位管理', en: 'Positions' },
  'menu.users': { zh: '用户管理', en: 'Users' },
  'dir.permissions': { zh: '权限中心', en: 'Permissions' },
  'menu.roles': { zh: '角色与权限', en: 'Roles & Permissions' },
  'menu.menus': { zh: '菜单与按钮', en: 'Menus & Buttons' },
  'dir.system': { zh: '系统管理', en: 'System' },
  'menu.dictionaries': { zh: '数据字典', en: 'Dictionaries' },
  'menu.settings': { zh: '系统参数', en: 'System Settings' },
  'menu.announcements': { zh: '公告管理', en: 'Announcements' },
  'menu.modules': { zh: '模块管理', en: 'Modules' },
  'dir.operations': { zh: '运行管理', en: 'Operations' },
  'menu.schedules': { zh: '计划管理', en: 'Schedules' },
  'menu.audit': { zh: '审计日志', en: 'Audit Logs' },
};

const ZH_TO_EN_MAP = new Map<string, string>(
  Object.values(BUILT_IN_MENU_LABELS).map((entry) => [entry.zh, entry.en]),
);

export function registerBuiltInMenuLabels(extra: Record<string, BuiltInMenuLabel>): void {
  for (const [code, label] of Object.entries(extra)) {
    BUILT_IN_MENU_LABELS[code] = label;
    ZH_TO_EN_MAP.set(label.zh, label.en);
  }
}

export function resolveBuiltInMenuTitle(
  code: string | null | undefined,
  dbTitle: string,
  locale: AppLocale,
): string {
  const trimmed = dbTitle.trim();
  if (!trimmed) return dbTitle;
  if (code) {
    const entry = BUILT_IN_MENU_LABELS[code];
    if (entry) {
      if (trimmed === entry.zh) {
        return locale === 'en-US' ? entry.en : entry.zh;
      }
      return dbTitle;
    }
  }
  return dbTitle;
}

export function resolveBuiltInTitleFallback(title: string, locale: AppLocale): string {
  if (locale !== 'en-US') return title;
  return ZH_TO_EN_MAP.get(title.trim()) ?? title;
}
