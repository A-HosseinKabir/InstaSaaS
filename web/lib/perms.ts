// Mirrors the backend PagePerms flags (bit values) and the keys used by the access API.
export const PERM = { DmAutomations: 1, CommentAutomations: 2, Inbox: 4, UnansweredComments: 8 } as const;
export type PermKey = keyof typeof PERM;

export const PERM_OPTIONS: { key: PermKey; title: string; hint: string }[] = [
  { key: 'DmAutomations', title: 'پاسخ دایرکت', hint: 'ساخت و ویرایش پاسخ‌های خودکار دایرکت' },
  { key: 'CommentAutomations', title: 'پاسخ کامنت', hint: 'ساخت و ویرایش پاسخ‌های خودکار کامنت' },
  { key: 'Inbox', title: 'دایرکت‌ها', hint: 'دیدن گفتگوها و جواب دادن' },
  { key: 'UnansweredComments', title: 'کامنت‌های بی‌پاسخ', hint: 'دیدن کامنت‌های بی‌پاسخ و جواب دادن' },
];

export const can = (perms: number | undefined, key: PermKey) => ((perms ?? 0) & PERM[key]) !== 0;
export const permTitle = (key: string) => PERM_OPTIONS.find((o) => o.key === key)?.title ?? key;
