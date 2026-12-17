import type { LocaleMessages } from '../../types';

const messages: LocaleMessages = {
  'audit.title': 'Audit Logs (Read-Only)',
  'audit.subtitle': 'Tracks security and business events with action substring match, exact TraceId lookup, and explicit UTC range queries (up to 90 days).',
  'audit.loadError': 'Failed to load audit logs',
  'audit.tableTitle': 'Audit Events',
  'audit.empty': 'No audit events found',
  'audit.total': '{total} audit events',
  'audit.colTime': 'Timestamp',
  'audit.colActor': 'Actor',
  'audit.actorSystem': 'System / Anonymous',
  'audit.actorSystemShort': 'System',
  'audit.colAction': 'Action',
  'audit.actionPlaceholder': 'Filter by action (e.g. users.update)',
  'audit.colResource': 'Resource',
  'audit.colOutcome': 'Outcome',
  'audit.tracePlaceholder': 'Exact TraceId lookup',
  'audit.colTimeRange': 'Time Range (UTC Precision)',
  'audit.rangeStart': 'Start time',
  'audit.rangeEnd': 'End time',
  'audit.detailTitle': 'Audit Event Details',
  'audit.detailId': 'Event ID',
  'audit.detailRawUtc': 'Raw UTC Timestamp',
  'audit.detailResourceType': 'Resource Type',
  'audit.detailResourceId': 'Resource ID',
  'audit.detailMetadata': 'Redacted Change Metadata',
};

export default messages;
