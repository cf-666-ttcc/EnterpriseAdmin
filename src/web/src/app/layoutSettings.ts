export type NavThemeMode = 'light' | 'realDark';
export type LayoutMode = 'side' | 'top' | 'mix';
export type ContentWidthMode = 'Fluid' | 'Fixed';
export type SiderMenuMode = 'sub' | 'group';

export interface LayoutPreferences {
  navTheme: NavThemeMode;
  colorPrimary: string;
  layout: LayoutMode;
  contentWidth: ContentWidthMode;
  fixedHeader: boolean;
  fixSiderbar: boolean;
  siderMenuType: SiderMenuMode;
  splitMenus: boolean;
  footerRender: false | undefined;
  menuHeaderRender: false | undefined;
}

export const THEME_COLOR_LIST = [
  { key: 'techBlue', color: '#1677FF', title: '科技蓝' },
  { key: 'daybreak', color: '#1890ff', title: '拂晓蓝（默认）' },
  { key: 'dust', color: '#F5222D', title: '薄暮红' },
  { key: 'volcano', color: '#FA541C', title: '火山橙' },
  { key: 'sunset', color: '#FAAD14', title: '日暮黄' },
  { key: 'cyan', color: '#13C2C2', title: '明青' },
  { key: 'green', color: '#52C41A', title: '极光绿' },
  { key: 'geekblue', color: '#2F54EB', title: '极客蓝' },
  { key: 'purple', color: '#722ED1', title: '酱紫' },
] as const;

export const DEFAULT_LAYOUT_PREFERENCES: LayoutPreferences = {
  navTheme: 'light',
  colorPrimary: '#1890ff',
  layout: 'mix',
  contentWidth: 'Fluid',
  fixedHeader: false,
  fixSiderbar: true,
  siderMenuType: 'sub',
  splitMenus: false,
  footerRender: false,
  menuHeaderRender: undefined,
};

const STORAGE_KEY_PREFIX = 'enterprise-admin.layout-settings:';
const HEX_COLOR_RE = /^#[0-9a-fA-F]{6}$/;

export function getLayoutStorageKey(userId: string): string {
  return `${STORAGE_KEY_PREFIX}${userId}`;
}

export function sanitizeLayoutPreferences(raw: unknown): LayoutPreferences {
  const input = (raw && typeof raw === 'object' ? raw : {}) as Record<string, unknown>;

  const layout: LayoutMode =
    input.layout === 'side' || input.layout === 'top' || input.layout === 'mix'
      ? input.layout
      : DEFAULT_LAYOUT_PREFERENCES.layout;

  const navTheme: NavThemeMode =
    input.navTheme === 'realDark' || input.navTheme === 'light'
      ? input.navTheme
      : DEFAULT_LAYOUT_PREFERENCES.navTheme;

  const colorPrimary =
    typeof input.colorPrimary === 'string' && HEX_COLOR_RE.test(input.colorPrimary)
      ? input.colorPrimary
      : DEFAULT_LAYOUT_PREFERENCES.colorPrimary;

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
