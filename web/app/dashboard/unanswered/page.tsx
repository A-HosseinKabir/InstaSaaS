'use client';

import Link from 'next/link';
import { useRef, useState } from 'react';
import { api, errorText } from '@/lib/api';
import { useAccount } from '@/lib/account';
import { can } from '@/lib/perms';
import { faDate, faNum } from '@/lib/format';
import type { CommentPostsData } from '@/lib/types';
import PageBar from '@/components/PageBar';
import { IconBack, IconComment } from '@/components/icons';
import { Empty, ErrorBox, Notice, PageHeader, Skeleton, useLoad, useToast } from '@/components/ui';

const sleep = (ms: number) => new Promise((r) => setTimeout(r, ms));

export default function UnansweredPostsPage() {
  const { selected, loading: accLoading } = useAccount();
  const { toast } = useToast();
  const accId = selected?.id;
  const allowed = can(selected?.perms, 'UnansweredComments');
  const { data, loading, error, reload } = useLoad(
    () => (accId && allowed ? api<CommentPostsData>(`/api/comments/posts?accountId=${accId}`) : Promise.resolve(null)), [accId, allowed]);
  const [refreshing, setRefreshing] = useState(false);
  const busy = useRef(false);

  // BoxAPI answers list_posts asynchronously (webhook): ask, then poll until the saved list changes.
  async function refreshPosts() {
    if (!accId || busy.current) return;
    busy.current = true; setRefreshing(true);
    try {
      const before = data?.updatedAt ?? null;
      await api(`/api/accounts/${accId}/posts/refresh?limit=50`, { method: 'POST' });
      for (let i = 0; i < 8; i++) {
        await sleep(2000);
        const r = await api<CommentPostsData>(`/api/comments/posts?accountId=${accId}`);
        if (r.updatedAt !== before) break;
      }
      reload();
    } catch (e) { toast(errorText(e), 'err'); }
    finally { busy.current = false; setRefreshing(false); }
  }

  // posts that have unanswered comments first
  const posts = [...(data?.posts ?? [])].sort((a, b) => Number(b.unanswered > 0) - Number(a.unanswered > 0));
  const total = (data?.posts.reduce((n, p) => n + p.unanswered, 0) ?? 0) + (data?.others.reduce((n, o) => n + o.unanswered, 0) ?? 0);

  return (
    <>
      <PageBar />
      <PageHeader title="کامنت‌های بی‌پاسخ" sub="پست را انتخاب کن تا کامنت‌های بدون جواب را ببینی." back="/dashboard"
        action={allowed ? <button className="btn btn-sm" onClick={() => void refreshPosts()} disabled={refreshing}>{refreshing ? 'در حال دریافت…' : 'به‌روزرسانی پست‌ها'}</button> : undefined} />

      {accLoading || loading ? <Skeleton h={92} n={4} /> :
        !selected ? <Empty title="پیجی وصل نیست" text="بعد از وصل کردن پیج، کامنت‌ها اینجا نمایش داده می‌شوند." /> :
        !allowed ? <Empty title="دسترسی نداری" text="مالک پیج این بخش را برای تو باز نکرده است." /> :
        error || !data ? <ErrorBox text={error ?? 'خطا'} onRetry={reload} /> : (
          <>
            <Notice kind="info">فقط کامنت‌هایی که بعد از فعال شدن این بخش رسیده‌اند ثبت می‌شوند. کامنت‌های قدیمی‌تر اینجا نیستند.</Notice>
            {total > 0 && <p className="muted small">{faNum(total)} کامنت بی‌پاسخ در کل</p>}

            {posts.length === 0 && data.others.length === 0 ? (
              <Empty title="هنوز پستی دریافت نشده" text="روی «به‌روزرسانی پست‌ها» بزن تا فهرست پست‌های پیج بیاید." />
            ) : (
              <ul className="list">
                {posts.map((p) => (
                  <li key={p.id}>
                    <Link href={`/dashboard/unanswered/${encodeURIComponent(p.id)}`} className="card item post-row">
                      <span className="post-thumb" aria-hidden="true">
                        {/* eslint-disable-next-line @next/next/no-img-element */}
                        {p.imageUrl ? <img src={p.imageUrl} alt="" referrerPolicy="no-referrer" /> : <IconComment />}
                      </span>
                      <span className="grow">
                        <b className="post-cap">{p.caption?.trim() || 'بدون متن'}</b>
                        <span className="muted small">{p.timestamp ? faDate(p.timestamp) : ''}</span>
                      </span>
                      {p.unanswered > 0
                        ? <span className="badge badge-err" aria-label={`${faNum(p.unanswered)} کامنت بی‌پاسخ`}>{faNum(p.unanswered)}</span>
                        : <span className="badge">بدون بی‌پاسخ</span>}
                      <IconBack style={{ width: 18, height: 18, opacity: .4 }} />
                    </Link>
                  </li>
                ))}
                {data.others.map((o) => (
                  <li key={o.mediaId}>
                    <Link href={`/dashboard/unanswered/${encodeURIComponent(o.mediaId || 'unknown')}`} className="card item post-row">
                      <span className="post-thumb" aria-hidden="true"><IconComment /></span>
                      <span className="grow"><b className="post-cap">پست یا لایو خارج از فهرست</b><span className="muted small">در فهرست پست‌ها پیدا نشد</span></span>
                      <span className="badge badge-err">{faNum(o.unanswered)}</span>
                      <IconBack style={{ width: 18, height: 18, opacity: .4 }} />
                    </Link>
                  </li>
                ))}
              </ul>
            )}
          </>
        )}
    </>
  );
}
