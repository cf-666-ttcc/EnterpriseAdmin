import React, { useEffect } from 'react';
import { Button, Divider, Drawer, Select, Switch, Tooltip, theme as antdTheme } from 'antd';
import { CheckOutlined, CloseOutlined, SettingOutlined, UndoOutlined } from '@ant-design/icons';
import type {
  ContentWidthMode,
  LayoutMode,
  LayoutPreferences,
  NavThemeMode,
  SiderMenuMode,
} from './layoutSettings';

const THEME_COLOR_LIST = [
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

const NAV_THEME_OPTIONS: { key: NavThemeMode; title: string }[] = [
  { key: 'light', title: '亮色菜单风格' },
  { key: 'realDark', title: '暗色菜单风格' },
];

const LAYOUT_OPTIONS: { key: LayoutMode; title: string }[] = [
  { key: 'side', title: '侧边菜单布局' },
  { key: 'top', title: '顶部菜单布局' },
  { key: 'mix', title: '混合菜单布局' },
];

const SIDER_MENU_OPTIONS: { key: SiderMenuMode; title: string }[] = [
  { key: 'sub', title: '经典模式' },
  { key: 'group', title: '分组模式' },
];

export interface ProSettingDrawerProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  settings: LayoutPreferences;
  onChange: (patch: Partial<LayoutPreferences>) => void;
  onReset: () => void;
}

/**
 * Keyboard-accessible Ant Design Pro setting drawer adapter.
 * Preserves official Pro visual styling while:
 * - Keeping dark theme intact when switching to `mix` layout
 * - Omitting colorWeak (never mutates `document.body`)
 * - Never exposing toggles that hide the unique header/navigation/account controls
 * - Never writing preferences to URL query parameters or backend
 */
export const ProSettingDrawer: React.FC<ProSettingDrawerProps> = ({
  open,
  onOpenChange,
  settings,
  onChange,
  onReset,
}) => {
  const { token } = antdTheme.useToken();

  useEffect(() => {
    if (!open) return;
    const onKeyDown = (event: KeyboardEvent) => {
      if (event.key !== 'Escape' || event.isComposing) return;
      if (document.querySelector('.ant-pro-setting-drawer-list .ant-select-open')) {
        return;
      }
      onOpenChange(false);
    };
    window.addEventListener('keydown', onKeyDown);
    return () => window.removeEventListener('keydown', onKeyDown);
  }, [onOpenChange, open]);

  return (
    <>
      <button
        type="button"
        className="ant-pro-setting-drawer-handle"
        aria-label={open ? '关闭布局与主题设置' : '打开布局与主题设置'}
        aria-expanded={open}
        onClick={() => onOpenChange(!open)}
        style={{ backgroundColor: token.colorPrimary }}
      >
        {open ? (
          <CloseOutlined style={{ color: '#fff', fontSize: 20 }} />
        ) : (
          <SettingOutlined style={{ color: '#fff', fontSize: 20 }} />
        )}
      </button>

      <Drawer
        title="布局与主题设置"
        open={open}
        size={300}
        placement="right"
        onClose={() => onOpenChange(false)}
        styles={{ body: { overflowY: 'auto' } }}
        footer={
          <Button block icon={<UndoOutlined />} onClick={onReset}>
            恢复默认
          </Button>
        }
      >
        <div className="ant-pro-setting-drawer-content">
          <section className="pro-setting-section">
            <h3 className="ant-pro-setting-drawer-body-title">整体风格设置</h3>
            <div className="ant-pro-setting-drawer-block-checkbox">
              {NAV_THEME_OPTIONS.map((item) => {
                const selected = settings.navTheme === item.key;
                return (
                  <Tooltip key={item.key} title={item.title}>
                    <button
                      type="button"
                      aria-label={item.title}
                      aria-pressed={selected}
                      className={`ant-pro-setting-drawer-block-checkbox-item ant-pro-setting-drawer-block-checkbox-item-${item.key}`}
                      onClick={() => onChange({ navTheme: item.key })}
                    >
                      {selected && (
                        <CheckOutlined
                          className="ant-pro-setting-drawer-block-checkbox-selectIcon"
                          style={{ color: token.colorPrimary }}
                        />
                      )}
                    </button>
                  </Tooltip>
                );
              })}
            </div>
          </section>

          <section className="pro-setting-section">
            <h3 className="ant-pro-setting-drawer-body-title">主题色</h3>
            <div className="ant-pro-setting-drawer-theme-color">
              {THEME_COLOR_LIST.map((item) => {
                const selected = settings.colorPrimary.toLowerCase() === item.color.toLowerCase();
                return (
                  <Tooltip key={item.key} title={item.title}>
                    <button
                      type="button"
                      aria-label={`主题色：${item.title}`}
                      aria-pressed={selected}
                      className="ant-pro-setting-drawer-theme-color-block"
                      style={{ backgroundColor: item.color }}
                      onClick={() => onChange({ colorPrimary: item.color })}
                    >
                      {selected && <CheckOutlined />}
                    </button>
                  </Tooltip>
                );
              })}
            </div>
          </section>

          <Divider />

          <section className="pro-setting-section">
            <h3 className="ant-pro-setting-drawer-body-title">导航模式</h3>
            <div className="ant-pro-setting-drawer-block-checkbox">
              {LAYOUT_OPTIONS.map((item) => {
                const selected = settings.layout === item.key;
                return (
                  <Tooltip key={item.key} title={item.title}>
                    <button
                      type="button"
                      aria-label={item.title}
                      aria-pressed={selected}
                      className={`ant-pro-setting-drawer-block-checkbox-item ant-pro-setting-drawer-block-checkbox-item-${item.key}`}
                      onClick={() => onChange({ layout: item.key })}
                    >
                      {selected && (
                        <CheckOutlined
                          className="ant-pro-setting-drawer-block-checkbox-selectIcon"
                          style={{ color: token.colorPrimary }}
                        />
                      )}
                    </button>
                  </Tooltip>
                );
              })}
            </div>
          </section>

          {(settings.layout === 'side' || settings.layout === 'mix') && (
            <section className="pro-setting-section">
              <h3 className="ant-pro-setting-drawer-body-title">侧边菜单类型</h3>
              <div className="pro-setting-sider-types">
                {SIDER_MENU_OPTIONS.map((item) => {
                  const selected = settings.siderMenuType === item.key;
                  return (
                    <Button
                      key={item.key}
                      size="small"
                      type={selected ? 'primary' : 'default'}
                      aria-pressed={selected}
                      onClick={() => onChange({ siderMenuType: item.key })}
                    >
                      {item.title}
                    </Button>
                  );
                })}
              </div>
            </section>
          )}

          <div className="ant-pro-setting-drawer-list">
            {settings.layout !== 'side' && (
              <div className="pro-setting-row">
                <span>内容区域宽度</span>
                <Select<ContentWidthMode>
                  size="small"
                  className="content-width"
                  aria-label="内容区域宽度"
                  value={settings.contentWidth}
                  style={{ width: 88 }}
                  options={[
                    { label: '定宽', value: 'Fixed' },
                    { label: '流式', value: 'Fluid' },
                  ]}
                  onChange={(value) => onChange({ contentWidth: value })}
                />
              </div>
            )}

            {settings.layout === 'top' && (
              <div className="pro-setting-row">
                <span>固定 Header</span>
                <Switch
                  size="small"
                  className="fixed-header"
                  aria-label="固定 Header"
                  checked={settings.fixedHeader}
                  onChange={(checked) => onChange({ fixedHeader: checked })}
                />
              </div>
            )}

            {settings.layout !== 'top' && (
              <div className="pro-setting-row">
                <span>固定侧边菜单</span>
                <Switch
                  size="small"
                  className="fix-siderbar"
                  aria-label="固定侧边菜单"
                  checked={settings.fixSiderbar}
                  onChange={(checked) => onChange({ fixSiderbar: checked })}
                />
              </div>
            )}

            {settings.layout === 'mix' && (
              <div className="pro-setting-row">
                <span>自动分割菜单</span>
                <Switch
                  size="small"
                  className="split-menus"
                  aria-label="自动分割菜单"
                  checked={settings.splitMenus}
                  onChange={(checked) => onChange({ splitMenus: checked })}
                />
              </div>
            )}
          </div>

          <Divider />

          <section className="pro-setting-section">
            <h3 className="ant-pro-setting-drawer-body-title">内容区域</h3>
            <div className="ant-pro-setting-drawer-list">
              <div className="pro-setting-row">
                <span>页脚</span>
                <Switch
                  size="small"
                  className="regional-footer"
                  aria-label="显示页脚"
                  checked={settings.footerRender !== false}
                  onChange={(checked) => onChange({ footerRender: checked ? undefined : false })}
                />
              </div>
              <div className="pro-setting-row">
                <span>菜单头</span>
                <Switch
                  size="small"
                  className="regional-menuHeader"
                  aria-label="显示菜单头"
                  checked={settings.menuHeaderRender !== false}
                  onChange={(checked) =>
                    onChange({ menuHeaderRender: checked ? undefined : false })
                  }
                />
              </div>
            </div>
          </section>
        </div>
      </Drawer>
    </>
  );
};
