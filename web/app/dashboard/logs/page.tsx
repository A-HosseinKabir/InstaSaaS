'use client';

import { useState } from 'react';
import { api } from '@/lib/api';
import { useAccount } from '@/lib/account';
import { faNum } from '@/lib/format';
import type { ReportData } from '@/lib/types';
import AccountHeader from '@/components/AccountHeader';
import { IconComment, IconDm, IconUsers } from '@/components/icons';
import { Empty, ErrorBox, PageHeader, Skeleton, useLoad } from '@/components/ui';

const RANGES = [{ d: 7, label: '۷ روز' }, { d: 30, label: '۳۰ روز' }, { d: 90, label: '۹۰ روز' }];

export default function ReportsPage() {
  const { selected, loading: accLoading } = useAccount();
  const [days, setDays] = useState(30);
  const accId = selected?.id;
  const { data, loading, error, reload } = useLoad(
    () => (accId ? api<ReportData>(`/api/reports?accountId=${accId}&days=${days}`) : Promise.resolve(null)), [accId, days]);

  return (
    <>
      <AccountHeader />
      <PageHeader title="گزارش‌ها" sub="خلاصهٔ کار ربات برای این پیج." />
      <div className="chips" role="group" aria-label="بازهٔ زمانی">
        {RANGES.map((r) => (
          <button key={r.d} className={`chip ${days === r.d ? '' : 'chip-btn'}`} aria-pressed={days === r.d} onClick={() => setDays(r.d)}>{r.label} گذشته</button>
        ))}
      </div>

      {accLoading || loading ? <Skeleton h={110} n={3} /> : error ? <ErrorBox text={error} onRetry={reload} /> :
        !selected || !data ? <Empty title="پیجی وصل نیست" text="بعد از وصل کردن پیج، گزارش‌ها اینجا نمایش داده می‌شوند." /> : (
          <section className="stack">
            <div className="card stat">
              <span className="item-ico"><IconDm /></span>
              <div><div className="stat-n num">{faNum(data.dmReplies)}</div><div className="muted">پاسخ دایرکت ارسال‌شده</div></div>
            </div>
            <div className="card stat">
              <span className="item-ico mint"><IconComment /></span>
              <div><div className="stat-n num">{faNum(data.commentReplies)}</div><div className="muted">پاسخ به کامنت ارسال‌شده</div></div>
            </div>
            <div className="card stat">
              <span className="item-ico coral"><IconUsers /></span>
              <div><div className="stat-n num">{faNum(data.followersGained)}</div><div className="muted">فالوور جذب‌شده با «فقط برای فالوورها»</div></div>
            </div>
          </section>
        )}
    </>
  );
}
