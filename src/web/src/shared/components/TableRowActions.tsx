import React from 'react';
import { App as AntdApp, Button, Dropdown, Popconfirm, Tooltip, type MenuProps } from 'antd';
import { EllipsisOutlined } from '@ant-design/icons';
import { useI18n } from '@/shared/i18n';

export interface TableRowActionConfirm {
  title: React.ReactNode;
  description?: React.ReactNode;
  okText?: React.ReactNode;
  cancelText?: React.ReactNode;
  onConfirm: () => void | Promise<unknown>;
}

export interface TableRowActionItem {
  key: string;
  label: React.ReactNode;
  icon?: React.ReactNode;
  danger?: boolean;
  disabled?: boolean;
  loading?: boolean;
  tooltip?: React.ReactNode;
  testId?: string;
  onClick?: () => void;
  confirm?: TableRowActionConfirm;
}

export interface TableRowActionsProps {
  items: readonly (TableRowActionItem | false | null | undefined)[];
  maxInline?: number;
  moreTestId?: string;
}

export const TableRowActions: React.FC<TableRowActionsProps> = ({
  items,
  maxInline = 3,
  moreTestId,
}) => {
  const { t } = useI18n();
  const { modal } = AntdApp.useApp();

  const visibleItems = items.filter((item): item is TableRowActionItem => Boolean(item));
  if (visibleItems.length === 0) return null;

  const inlineItems = visibleItems.slice(0, maxInline);
  const overflowItems = visibleItems.slice(maxInline);

  const menuItems: MenuProps['items'] = overflowItems.map((item) => {
    const labelNode = item.testId ? (
      <span data-testid={item.testId}>{item.label}</span>
    ) : (
      item.label
    );

    return {
      key: item.key,
      icon: item.icon,
      danger: item.danger,
      disabled: item.disabled || item.loading,
      label: item.tooltip ? (
        <Tooltip title={item.tooltip}>
          <span>{labelNode}</span>
        </Tooltip>
      ) : (
        labelNode
      ),
      onClick:
        item.disabled || item.loading
          ? undefined
          : () => {
              if (item.confirm) {
                modal.confirm({
                  title: item.confirm.title,
                  content: item.confirm.description,
                  okText: item.confirm.okText ?? t('common.confirm'),
                  cancelText: item.confirm.cancelText ?? t('common.cancel'),
                  okButtonProps: item.danger ? { danger: true } : undefined,
                  onOk: () => item.confirm!.onConfirm(),
                });
                return;
              }
              item.onClick?.();
            },
    };
  });

  return (
    <div className="table-row-actions">
      {inlineItems.map((item) => {
        const button = (
          <Button
            key={item.key}
            type="link"
            size="small"
            danger={item.danger}
            icon={item.icon}
            disabled={item.disabled}
            loading={item.loading}
            data-testid={item.testId}
            onClick={item.confirm ? undefined : item.onClick}
          >
            {item.label}
          </Button>
        );

        const actionNode = item.confirm ? (
          <Popconfirm
            key={item.key}
            title={item.confirm.title}
            description={item.confirm.description}
            okText={item.confirm.okText ?? t('common.confirm')}
            cancelText={item.confirm.cancelText ?? t('common.cancel')}
            okButtonProps={item.danger ? { danger: true } : undefined}
            disabled={item.disabled}
            onConfirm={item.confirm.onConfirm}
          >
            {button}
          </Popconfirm>
        ) : (
          button
        );

        return item.tooltip ? (
          <Tooltip key={item.key} title={item.tooltip}>
            <span>{actionNode}</span>
          </Tooltip>
        ) : (
          actionNode
        );
      })}

      {overflowItems.length > 0 && (
        <Dropdown menu={{ items: menuItems }} trigger={['click']} placement="bottomRight">
          <Button
            type="text"
            size="small"
            icon={<EllipsisOutlined />}
            aria-label={t('common.moreActions')}
            title={t('common.moreActions')}
            data-testid={moreTestId}
          />
        </Dropdown>
      )}
    </div>
  );
};
