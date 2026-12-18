export const ANNOUNCEMENT_ACTIONS = {
  manage: { permission: 'announcements.manage', button: 'btn.announcements.manage' },
  publish: { permission: 'announcements.publish', button: 'btn.announcements.publish' },
  withdraw: { permission: 'announcements.withdraw', button: 'btn.announcements.withdraw' },
  receipts: { permission: 'announcements.receipts', button: 'btn.announcements.receipts' },
} as const;
