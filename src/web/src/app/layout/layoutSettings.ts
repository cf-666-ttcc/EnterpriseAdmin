export type NavThemeMode = 'light' | 'realDark' | 'system';
export type ResolvedNavTheme = 'light' | 'realDark';
export type LayoutMode = 'side' | 'top' | 'mix';
export type ContentWidthMode = 'Fluid' | 'Fixed';
export type SiderMenuMode = 'sub' | 'group';
export type TableDensityMode = 'large' | 'middle' | 'small';

export interface LayoutPreferences {
  navTheme: NavThemeMode;
  /** Undefined when following the site brand primary color (F09). */
  colorPrimary?: string;
  layout: LayoutMode;
  contentWidth: ContentWidthMode;
  fixedHeader: boolean;
  fixSiderbar: boolean;
  siderMenuType: SiderMenuMode;
  splitMenus: boolean;
  siderCollapsed: boolean;
  tableDensity: TableDensityMode;
  footerRender: false | undefined;
  menuHeaderRender: false | undefined;
}

export const THEME_COLOR_LIST = [
  { key: 'techBlue', color: '#1677FF', titleKey: 'shell.colorTechBlue', title: '科技蓝' },
  { key: 'daybreak', color: '#1890ff', titleKey: 'shell.colorDaybreak', title: '拂晓蓝（默认）' },
  { key: 'dust', color: '#F5222D', titleKey: 'shell.colorDust', title: '薄暮红' },
  { key: 'volcano', color: '#FA541C', titleKey: 'shell.colorVolcano', title: '火山橙' },
  { key: 'sunset', color: '#FAAD14', titleKey: 'shell.colorSunset', title: '日暮黄' },
  { key: 'cyan', color: '#13C2C2', titleKey: 'shell.colorCyan', title: '明青' },
  { key: 'green', color: '#52C41A', titleKey: 'shell.colorGreen', title: '极光绿' },
  { key: 'geekblue', color: '#2F54EB', titleKey: 'shell.colorGeekblue', title: '极客蓝' },
  { key: 'purple', color: '#722ED1', titleKey: 'shell.colorPurple', title: '酱紫' },
] as const;

export const DEFAULT_LAYOUT_PREFERENCES: LayoutPreferences = {
  navTheme: 'light',
  colorPrimary: undefined,
  layout: 'mix',
  contentWidth: 'Fluid',
  fixedHeader: false,
  fixSiderbar: true,
  siderMenuType: 'sub',
  splitMenus: false,
  siderCollapsed: false,
  tableDensity: 'middle',
  footerRender: false,
  menuHeaderRender: undefined,
};

const STORAGE_KEY_PREFIX = 'enterprise-admin.layout-settings:';
const HEX_COLOR_RE = /^#[0-9a-fA-F]{6}$/;

export function getLayoutStorageKey(userId: string): string {
  return `${STORAGE_KEY_PREFIX}${userId}`;
}

export function resolveEffectiveNavTheme(
  navTheme: NavThemeMode,
  prefersDark: boolean,
): ResolvedNavTheme {
  if (navTheme === 'system') {
    return prefersDark ? 'realDark' : 'light';
  }
  return navTheme;
}

export function sanitizeLayoutPreferences(raw: unknown): LayoutPreferences {
  const input = (raw && typeof raw === 'object' ? raw : {}) as Record<string, unknown>;

  const layout: LayoutMode =
    input.layout === 'side' || input.layout === 'top' || input.layout === 'mix'
      ? input.layout
      : DEFAULT_LAYOUT_PREFERENCES.layout;

  const navTheme: NavThemeMode =
    input.navTheme === 'realDark' || input.navTheme === 'light' || input.navTheme === 'system'
      ? input.navTheme
      : DEFAULT_LAYOUT_PREFERENCES.navTheme;

  const colorPrimary =
    typeof input.colorPrimary === 'string' && HEX_COLOR_RE.test(input.colorPrimary)
      ? input.colorPrimary
      : undefined;

  const contentWidth: ContentWidthMode =
    layout === 'side'
      ? 'Fluid'
      : input.contentWidth === 'Fixed' || input.contentWidth === 'Fluid'
        ? input.contentWidth
        : layout === 'top'
          ? 'Fixed'
          : 'Fluid';

  const fixedHeader =
    layout === 'top' && typeof input.fixedHeader === 'boolean' ? input.fixedHeader : false;

  const fixSiderbar =
    layout === 'top'
      ? false
      : typeof input.fixSiderbar === 'boolean'
        ? input.fixSiderbar
        : DEFAULT_LAYOUT_PREFERENCES.fixSiderbar;

  const siderMenuType: SiderMenuMode =
    layout !== 'top' && (input.siderMenuType === 'group' || input.siderMenuType === 'sub')
      ? input.siderMenuType
      : DEFAULT_LAYOUT_PREFERENCES.siderMenuType;

  const splitMenus =
    layout === 'mix' && typeof input.splitMenus === 'boolean' ? input.splitMenus : false;

  const siderCollapsed =
    typeof input.siderCollapsed === 'boolean'
      ? input.siderCollapsed
      : DEFAULT_LAYOUT_PREFERENCES.siderCollapsed;

  const tableDensity: TableDensityMode =
    input.tableDensity === 'large' || input.tableDensity === 'middle' || input.tableDensity === 'small'
      ? input.tableDensity
      : DEFAULT_LAYOUT_PREFERENCES.tableDensity;

  const footerRender: false | undefined =
    input.footerRender === true || input.footerRender === undefined
      ? input.footerRender === true
        ? undefined
        : input.footerRender
      : DEFAULT_LAYOUT_PREFERENCES.footerRender;

  const menuHeaderRender: false | undefined =
    input.menuHeaderRender === false ? false : DEFAULT_LAYOUT_PREFERENCES.menuHeaderRender;

  return {
    navTheme,
    colorPrimary,
    layout,
    contentWidth,
    fixedHeader,
    fixSiderbar,
    siderMenuType,
    splitMenus,
    siderCollapsed,
    tableDensity,
    footerRender,
    menuHeaderRender,
  };
}

/**
 * Applies a partial preference update while preserving compatible options.
 * Switching to `mix` layout intentionally preserves `realDark` rather than resetting to `light`.
 */
export function patchLayoutPreferences(
  prev: LayoutPreferences,
  patch: Partial<LayoutPreferences>,
): LayoutPreferences {
  const merged: Record<string, unknown> = {
    ...prev,
    ...patch,
    footerRender:
      'footerRender' in patch
        ? patch.footerRender !== false
        : prev.footerRender !== false,
    menuHeaderRender:
      'menuHeaderRender' in patch
        ? patch.menuHeaderRender
        : prev.menuHeaderRender,
  };

  if (patch.layout && patch.layout !== prev.layout) {
    if (!('contentWidth' in patch)) {
      merged.contentWidth = patch.layout === 'top' ? 'Fixed' : 'Fluid';
    }
    if (patch.layout !== 'mix') {
      merged.splitMenus = false;
    }
    if (patch.layout === 'top') {
      merged.fixSiderbar = false;
    } else if (prev.layout === 'top' && !('fixSiderbar' in patch)) {
      merged.fixSiderbar = DEFAULT_LAYOUT_PREFERENCES.fixSiderbar;
    }
  }

  return sanitizeLayoutPreferences(merged);
}

export function areLayoutPreferencesEqual(a: LayoutPreferences, b: LayoutPreferences): boolean {
  return (
    a.navTheme === b.navTheme &&
    a.colorPrimary === b.colorPrimary &&
    a.layout === b.layout &&
    a.contentWidth === b.contentWidth &&
    a.fixedHeader === b.fixedHeader &&
    a.fixSiderbar === b.fixSiderbar &&
    a.siderMenuType === b.siderMenuType &&
    a.splitMenus === b.splitMenus &&
    a.siderCollapsed === b.siderCollapsed &&
    a.tableDensity === b.tableDensity &&
    a.footerRender === b.footerRender &&
    a.menuHeaderRender === b.menuHeaderRender
  );
}

export function loadUserLayoutPreferences(userId: string): LayoutPreferences {
  try {
    const raw = window.localStorage.getItem(getLayoutStorageKey(userId));
    if (!raw) return DEFAULT_LAYOUT_PREFERENCES;
    return sanitizeLayoutPreferences(JSON.parse(raw));
  } catch {
    return DEFAULT_LAYOUT_PREFERENCES;
  }
}

export function saveUserLayoutPreferences(userId: string, prefs: LayoutPreferences): void {
  try {
    const serialized = {
      ...prefs,
      footerRender: prefs.footerRender !== false,
      menuHeaderRender: prefs.menuHeaderRender !== false,
    };
    window.localStorage.setItem(getLayoutStorageKey(userId), JSON.stringify(serialized));
  } catch {
    // Ignore storage quota/privacy-mode errors
  }
}

export function clearUserLayoutPreferences(userId: string): void {
  try {
    window.localStorage.removeItem(getLayoutStorageKey(userId));
  } catch {
    // Ignore storage errors
  }
}
