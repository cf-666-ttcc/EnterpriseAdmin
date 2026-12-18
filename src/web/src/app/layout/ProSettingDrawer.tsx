import React, { useEffect } from 'react';
import { Button, Divider, Drawer, Select, Switch, Tooltip, theme as antdTheme } from 'antd';
import { CheckOutlined, CloseOutlined, SettingOutlined, UndoOutlined } from '@ant-design/icons';
import { useSiteBrand } from '../providers/BrandContext';
import {
  THEME_COLOR_LIST,
  type ContentWidthMode,
  type LayoutMode,
  type LayoutPreferences,
  type NavThemeMode,
  type SiderMenuMode,
  type TableDensityMode,
} from './layoutSettings';
import { useI18n } from '@/shared/i18n';

export interface ProSettingDrawerProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  settings: LayoutPreferences;
  onChange: (patch: Partial<LayoutPreferences>) => void;
  onReset: () => void;
}

/**
 * Keyboard-accessible Ant Design Pro setting drawer adapter.
 */
export const ProSettingDrawer: React.FC<ProSettingDrawerProps> = React.memo(({
  open,
  onOpenChange,
  settings,
  onChange,
  onReset,
}) => {
  const { token } = antdTheme.useToken();
  const { t } = useI18n();
  const brand = useSiteBrand();

  const navThemeOptions: { key: NavThemeMode; title: string }[] = [
    { key: 'light', title: t('shell.settingThemeLight') },
    { key: 'realDark', title: t('shell.settingThemeDark') },
    { key: 'system', title: t('shell.settingThemeSystem') },
  ];

  const layoutOptions: { key: LayoutMode; title: string }[] = [
    { key: 'side', title: t('shell.settingLayoutSide') },
    { key: 'top', title: t('shell.settingLayoutTop') },
    { key: 'mix', title: t('shell.settingLayoutMix') },
  ];

  const siderMenuOptions: { key: SiderMenuMode; title: string }[] = [
    { key: 'sub', title: t('shell.settingSiderSub') },
    { key: 'group', title: t('shell.settingSiderGroup') },
  ];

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

  const effectivePrimaryColor = settings.colorPrimary ?? brand.primaryColor;

  return (
    <>
      <button
        type="button"
        className="ant-pro-setting-drawer-handle"
        aria-label={open ? t('shell.settingDrawerClose') : t('shell.settingDrawerOpen')}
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
        title={t('shell.settingDrawerTitle')}
        open={open}
        size={300}
        placement="right"
        destroyOnHidden
        onClose={() => onOpenChange(false)}
        styles={{ body: { overflowY: 'auto' } }}
        footer={
          <Button block icon={<UndoOutlined />} onClick={onReset}>
            {t('shell.settingReset')}
          </Button>
        }
      >
        {open && <div className="ant-pro-setting-drawer-content">
          <section className="pro-setting-section">
            <h3 className="ant-pro-setting-drawer-body-title">{t('shell.settingOverallStyle')}</h3>
            <div className="ant-pro-setting-drawer-block-checkbox">
              {navThemeOptions.map((item) => {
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
            <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center', marginBottom: 8 }}>
              <h3 className="ant-pro-setting-drawer-body-title" style={{ margin: 0 }}>
                {t('shell.settingThemeColor')}
              </h3>
              {settings.colorPrimary && (
                <Button
                  type="link"
                  size="small"
                  style={{ padding: 0 }}
                  onClick={() => onChange({ colorPrimary: undefined })}
                >
                  {t('shell.settingThemeColorFollowBrand')}
                </Button>
              )}
            </div>
            <div className="ant-pro-setting-drawer-theme-color">
              {THEME_COLOR_LIST.map((item) => {
                const selected = effectivePrimaryColor.toLowerCase() === item.color.toLowerCase();
                const colorTitle = t(item.titleKey);
                return (
                  <Tooltip key={item.key} title={colorTitle}>
                    <button
                      type="button"
                      aria-label={t('shell.settingThemeColorLabel', { title: colorTitle })}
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
            <h3 className="ant-pro-setting-drawer-body-title">{t('shell.settingNavMode')}</h3>
            <div className="ant-pro-setting-drawer-block-checkbox">
              {layoutOptions.map((item) => {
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
              <h3 className="ant-pro-setting-drawer-body-title">{t('shell.settingSiderMenuType')}</h3>
              <div className="pro-setting-sider-types">
                {siderMenuOptions.map((item) => {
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
                <span>{t('shell.settingContentWidth')}</span>
                <Select<ContentWidthMode>
                  size="small"
                  className="content-width"
                  aria-label={t('shell.settingContentWidth')}
                  value={settings.contentWidth}
                  style={{ width: 88 }}
                  options={[
                    { label: t('shell.settingWidthFixed'), value: 'Fixed' },
                    { label: t('shell.settingWidthFluid'), value: 'Fluid' },
                  ]}
                  onChange={(value) => onChange({ contentWidth: value })}
                />
              </div>
            )}

            {settings.layout === 'top' && (
              <div className="pro-setting-row">
                <span>{t('shell.settingFixedHeader')}</span>
                <Switch
                  size="small"
                  className="fixed-header"
                  aria-label={t('shell.settingFixedHeader')}
                  checked={settings.fixedHeader}
                  onChange={(checked) => onChange({ fixedHeader: checked })}
                />
              </div>
            )}

            {settings.layout !== 'top' && (
              <div className="pro-setting-row">
                <span>{t('shell.settingFixSiderbar')}</span>
                <Switch
                  size="small"
                  className="fix-siderbar"
                  aria-label={t('shell.settingFixSiderbar')}
                  checked={settings.fixSiderbar}
                  onChange={(checked) => onChange({ fixSiderbar: checked })}
                />
              </div>
            )}

            {settings.layout === 'mix' && (
              <div className="pro-setting-row">
                <span>{t('shell.settingSplitMenus')}</span>
                <Switch
                  size="small"
                  className="split-menus"
                  aria-label={t('shell.settingSplitMenus')}
                  checked={settings.splitMenus}
                  onChange={(checked) => onChange({ splitMenus: checked })}
                />
              </div>
            )}

            {settings.layout !== 'top' && (
              <div className="pro-setting-row">
                <span>{t('shell.settingSiderCollapsed')}</span>
                <Switch
                  size="small"
                  className="sider-collapsed"
                  aria-label={t('shell.settingSiderCollapsed')}
                  checked={settings.siderCollapsed}
                  onChange={(checked) => onChange({ siderCollapsed: checked })}
                />
              </div>
            )}

            <div className="pro-setting-row">
              <span>{t('shell.settingTableDensity')}</span>
              <Select<TableDensityMode>
                size="small"
                className="table-density"
                aria-label={t('shell.settingTableDensity')}
                value={settings.tableDensity}
                style={{ width: 88 }}
                options={[
                  { label: t('common.tableDensityLarge'), value: 'large' },
                  { label: t('common.tableDensityMiddle'), value: 'middle' },
                  { label: t('common.tableDensitySmall'), value: 'small' },
                ]}
                onChange={(value) => onChange({ tableDensity: value })}
              />
            </div>
          </div>

          <Divider />

          <section className="pro-setting-section">
            <h3 className="ant-pro-setting-drawer-body-title">{t('shell.settingContentArea')}</h3>
            <div className="ant-pro-setting-drawer-list">
              <div className="pro-setting-row">
                <span>{t('shell.settingFooter')}</span>
                <Switch
                  size="small"
                  className="regional-footer"
                  aria-label={t('shell.settingFooterAria')}
                  checked={settings.footerRender !== false}
                  onChange={(checked) => onChange({ footerRender: checked ? undefined : false })}
                />
              </div>
              <div className="pro-setting-row">
                <span>{t('shell.settingMenuHeader')}</span>
                <Switch
                  size="small"
                  className="regional-menuHeader"
                  aria-label={t('shell.settingMenuHeaderAria')}
                  checked={settings.menuHeaderRender !== false}
                  onChange={(checked) =>
                    onChange({ menuHeaderRender: checked ? undefined : false })
                  }
                />
              </div>
            </div>
          </section>
        </div>}
      </Drawer>
    </>
  );
});
