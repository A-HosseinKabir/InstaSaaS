'use client';

import Link from 'next/link';
import { api } from '@/lib/api';
import { useAccount } from '@/lib/account';
import { useAuth } from '@/lib/auth';
import { faNum } from '@/lib/format';
import type { Automation, Subscription } from '@/lib/types';
import AccountHeader from '@/components/AccountHeader';
import { IconCheck, IconComment, IconDm } from '@/components/icons';
import { ErrorBox, Skeleton, useLoad } from '@/components/ui';

export default function Home() {
  const { canEdit } = useAuth();
  const { selected, accounts, loading: accLoading } = useAccount();
  const accId = selected?.id;
  const { data, loading, error, reload } = useLoad(async () => {
    const [subscription, automations] = await Promise.all([
      api<Subscription>('/api/billing/subscription'),
      accId ? api<Automation[]>(`/api/automations?accountId=${accId}`) : Promise.resolve([] as Automation[]),
    ]);
    return { subscription, automations };
  }, [accId]);

  if (accLoading || loading) return <><Skeleton h={64} /><Skeleton h={120} n={2} /></>;
  if (error || !data) return <ErrorBox text={error ?? 'خطا'} onRetry={reload} />;

  const { subscription: sub, automations } = data;
  const hasPage = accounts.length > 0;
  const expired = sub.status === 'Expired' || sub.status === 'Cancelled';
  const dm = automations.filter((a) => a.triggerType === 'Dm');
  const cm = automations.filter((a) => a.triggerType === 'Comment');
  const active = (l: Automation[]) => l.filter((a) => a.isActive).length;

  return (
    <>
      <AccountHeader />

      {expired && (
        <div className="notice notice-err">
          <span>اشتراکت تمام شده؛ پاسخ‌های خودکار فعلاً ارسال نمی‌شوند.</span>
          <Link href="/dashboard/billing" className="btn btn-sm btn-primary">تمدید</Link>
        </div>
      )}
      {!expired && sub.daysLeft != null && sub.daysLeft <= 3 && (
        <div className="notice notice-warn">
          <span>{faNum(sub.daysLeft)} روز تا پایان اشتراک مانده است.</span>
          <Link href="/dashboard/billing" className="btn btn-sm">تمدید</Link>
        </div>
      )}

      {hasPage ? (
        <section className="stack" aria-label="بخش‌ها">
          <Link href="/dashboard/dm" className="card big-card">
            <span className="item-ico"><IconDm /></span>
            <span className="grow">
              <b className="big-title">پاسخ دایرکت</b>
              <span className="muted">جواب خودکار به پیام‌هایی که در دایرکت می‌آید.</span>
              <span className="badge badge-brand" style={{ marginTop: 8 }}>{dm.length ? `${faNum(active(dm))} فعال از ${faNum(dm.length)}` : 'هنوز چیزی نساخته‌ای'}</span>
            </span>
          </Link>
          <Link href="/dashboard/comments" className="card big-card">
            <span className="item-ico mint"><IconComment /></span>
            <span className="grow">
              <b className="big-title">پاسخ کامنت</b>
              <span className="muted">جواب خودکار به کامنت‌های زیر پست‌ها و لایو.</span>
              <span className="badge badge-ok" style={{ marginTop: 8 }}>{cm.length ? `${faNum(active(cm))} فعال از ${faNum(cm.length)}` : 'هنوز چیزی نساخته‌ای'}</span>
            </span>
          </Link>
        </section>
      ) : (
        <section className="card" aria-label="شروع">
          <h3 style={{ marginBottom: 12 }}>برای شروع این کارها را انجام بده</h3>
          <div className="checklist">
            <Link href="/dashboard/accounts" className="check">
              <span className="check-dot" />
              <span><b className="check-title">پیج اینستاگرام را وصل کن</b><br /><span className="muted small">امن و رسمی؛ رمزت را نمی‌گیریم</span></span>
            </Link>
            <Link href="/dashboard/billing" className={`check ${sub.status === 'Active' ? 'done' : ''}`}>
              <span className="check-dot">{sub.status === 'Active' && <IconCheck />}</span>
              <span><b className="check-title">اشتراک را فعال نگه دار</b><br /><span className="muted small">بعد از دورهٔ رایگان</span></span>
            </Link>
          </div>
        </section>
      )}

      {!canEdit && hasPage && <p className="muted small">نقش «بیننده» فقط می‌تواند ببیند.</p>}
    </>
  );
}
