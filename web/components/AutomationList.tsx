'use client';

import Link from 'next/link';
import { useState } from 'react';
import { api, errorText } from '@/lib/api';
import { useAccount } from '@/lib/account';
import { useAuth } from '@/lib/auth';
import { faNum } from '@/lib/format';
import { previewText } from '@/lib/messages';
import type { Automation } from '@/lib/types';
import AccountHeader from './AccountHeader';
import { IconComment, IconDm, IconPlus } from './icons';
import { ConfirmSheet, Empty, ErrorBox, PageHeader, Skeleton, Switch, useLoad, useToast } from './ui';

// List of one kind of automation (direct replies OR comment replies) for the page chosen in the header.
export default function AutomationList({ trigger }: { trigger: 'Dm' | 'Comment' }) {
  const isDm = trigger === 'Dm';
  const { canEdit } = useAuth();
  const { selected, loading: accLoading } = useAccount();
  const { toast } = useToast();
  const accId = selected?.id;
  const { data, setData, loading, error, reload } = useLoad(
    () => (accId ? api<Automation[]>(`/api/automations?accountId=${accId}`) : Promise.resolve([] as Automation[])), [accId]);
  const [del, setDel] = useState<Automation | null>(null);
  const [busy, setBusy] = useState(false);

  const items = (data ?? []).filter((a) => a.triggerType === trigger);
  const newHref = isDm ? '/dashboard/dm/new' : '/dashboard/comments/new';

  async function toggle(a: Automation, v: boolean) {
    if (!data) return;
    setData(data.map((x) => (x.id === a.id ? { ...x, isActive: v } : x)));   // optimistic
    try { await api(`/api/automations/${a.id}/active`, { method: 'PATCH', body: { isActive: v } }); }
    catch (e) { toast(errorText(e), 'err'); reload(); }
  }
  async function remove() {
    if (!del) return;
    setBusy(true);
    try { await api(`/api/automations/${del.id}`, { method: 'DELETE' }); toast('حذف شد'); setDel(null); reload(); }
    catch (e) { toast(errorText(e), 'err'); }
    finally { setBusy(false); }
  }

  const describe = (a: Automation) => {
    if (a.matchAll) return isDm ? 'هر پیامی' : 'هر کامنتی';
    return a.keywords.split(',').filter(Boolean).slice(0, 4).join('، ');
  };
  const where = (a: Automation) => {
    if (isDm) return a.dmScope === 'StoryReplyOnly' ? 'ریپلای استوری' : 'همهٔ پیام‌ها';
    const scope = a.commentScope === 'Live' ? 'لایو' : a.commentScope === 'SpecificPosts' ? `${faNum(a.postIds.length)} پست` : 'همهٔ پست‌ها';
    const ch = a.replyChannel === 'Comment' ? 'زیر کامنت' : a.replyChannel === 'Dm' ? 'دایرکت' : 'کامنت + دایرکت';
    return `${scope} · ${ch}`;
  };

  return (
    <>
      <AccountHeader />
      <PageHeader back="/dashboard" title={isDm ? 'پاسخ دایرکت' : 'پاسخ کامنت'}
        sub={isDm ? 'وقتی کسی در دایرکت پیام داد، این جواب را بده.' : 'وقتی کسی زیر پست کامنت گذاشت، این جواب را بده.'}
        action={canEdit && selected ? <Link href={newHref} className="btn btn-primary btn-sm"><IconPlus style={{ width: 18, height: 18 }} /> جدید</Link> : undefined} />

      {accLoading || loading ? <Skeleton h={110} n={3} /> : error ? <ErrorBox text={error} onRetry={reload} /> :
        !selected ? (
          <Empty title="اول باید پیج وصل کنی" text="اتوماسیون روی یک پیج کار می‌کند. وصل کردن پیج یک دقیقه طول می‌کشد."
            action={canEdit ? <Link href="/dashboard/accounts" className="btn btn-primary">وصل کردن پیج</Link> : undefined} />
        ) : items.length === 0 ? (
          <Empty title="هنوز چیزی نساخته‌ای"
            text={isDm ? 'مثلاً: هر کس نوشت «قیمت»، لیست قیمت‌ها را برایش بفرست.' : 'مثلاً: هر کس زیر پست نوشت «آدرس»، آدرس را در دایرکتش بفرست.'}
            action={canEdit ? <Link href={newHref} className="btn btn-primary">ساخت اولین مورد</Link> : undefined} />
        ) : (
          <ul className="list">
            {items.map((a) => (
              <li key={a.id} className="card bubble-card">
                <div className="item" style={{ alignItems: 'flex-start' }}>
                  <span className="item-ico">{isDm ? <IconDm /> : <IconComment />}</span>
                  <div className="grow">
                    <div className="row" style={{ justifyContent: 'space-between', gap: 8 }}>
                      <span className="item-title">{describe(a)}</span>
                      <Switch checked={a.isActive} onChange={(v) => toggle(a, v)} disabled={!canEdit} label={`فعال بودن ${describe(a)}`} />
                    </div>
                    <p className="muted small" style={{ marginTop: 4 }}>{where(a)}{a.requireFollow ? ' · فقط فالوورها' : ''}</p>
                    <p className="muted small" style={{ marginTop: 6, display: '-webkit-box', WebkitLineClamp: 2, WebkitBoxOrient: 'vertical', overflow: 'hidden' }}>
                      {a.responses[0] ? previewText(a.responses[0]) : a.publicReplyText ?? ''}
                    </p>
                    {canEdit && (
                      <div className="row" style={{ marginTop: 10, justifyContent: 'flex-end', gap: 8 }}>
                        <button className="btn btn-ghost btn-sm" onClick={() => setDel(a)}>حذف</button>
                        <Link href={`/dashboard/automations/${a.id}`} className="btn btn-sm">ویرایش</Link>
                      </div>
                    )}
                  </div>
                </div>
              </li>
            ))}
          </ul>
        )}

      <ConfirmSheet open={!!del} onClose={() => setDel(null)} busy={busy} danger title="این مورد حذف شود؟"
        text="بعد از حذف، دیگر به این شرط جواب خودکار داده نمی‌شود. اگر فقط می‌خواهی موقتاً متوقف شود، آن را خاموش کن."
        confirmLabel="حذف" onConfirm={remove} />
    </>
  );
}
