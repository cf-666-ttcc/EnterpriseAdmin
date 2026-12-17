export const SCHEDULE_BUTTON_CODES = {
  MANAGE: 'btn.schedules.manage',
  RUN: 'btn.schedules.run',
} as const;

export const SCHEDULE_ACTIONS = {
  manage: { permission: 'schedules.manage', button: SCHEDULE_BUTTON_CODES.MANAGE },
  run: { permission: 'schedules.run', button: SCHEDULE_BUTTON_CODES.RUN },
} as const;
