import type { InboxConversation, InboxLabelKey } from './types';

export const LABELS: { key: InboxLabelKey; title: string }[] = [
  { key: 'AwaitingPayment', title: 'منتظر واریز' },
  { key: 'Purchased', title: 'خرید نهایی' },
  { key: 'NeedsFollowUp', title: 'نیاز به پیگیری' },
  { key: 'Important', title: 'مهم' },
];
// "Answered" is not assignable: it is a filter for conversations where we wrote last.
export const FILTER_LABELS: { key: InboxLabelKey | 'Answered'; title: string }[] = [...LABELS, { key: 'Answered', title: 'پاسخ داده شده' }];
export const labelTitle = (k: InboxLabelKey) => LABELS.find((l) => l.key === k)?.title ?? k;

// Name shown for a customer: @username when we know it, otherwise a short id (the profile arrives a moment later).
export const displayName = (c: Pick<InboxConversation, 'username' | 'igUserId'>) =>
  c.username ? `@${c.username}` : `کاربر ${c.igUserId.slice(-4)}`;
