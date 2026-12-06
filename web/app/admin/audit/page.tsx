'use client';

import { AdminHeader } from '@/components/admin';
import { useState } from 'react';
import { api } from '@/lib/api';
import { faDateTime } from '@/lib/format';
import type { AdminAuditRow } from '@/lib/types';
import { ErrorBox, Skeleton, useLoad } from '@/components/ui';

const LABEL: Record<string, string> = {
  'user.block': 'مسدود کردن کاربر', 'user.unblock': 'رفع مسدودی', 'tenant.grant': 'اعطای پلن', 'tenant.extend': 'تغییر مدت اشتراک', 'tenant.revoke': 'لغو اشتراک',
  'payment.verify': 'استعلام پرداخت', 'plan.create': 'ساخت پلن', 'plan.update': 'ویرایش پلن', 'plan.delete': 'حذف پلن', 'plan.trial': 'تعیین پلن آزمایشی',
  'coupon.create': 'ساخت کد تخفیف', 'coupon.update': 'ویرایش کد تخفیف', 'coupon.delete': 'حذف کد تخفیف',
};

export default function AdminAudit() {
  const [page, setPage] = useState(1);
  const { data, loading, error, reload } = useLoad(() => api<AdminAuditRow[]>(`/api/admin/audit?page=${page}`), [page]);
  return (
    <>
      <AdminHeader title="گزارش تغییرات" sub="هر کاری که مدیر انجام داده" />
      {loading ? <Skeleton h={60} n={5} /> : error || !data ? <ErrorBox text={error ?? 'خطا'} onRetry={reload} /> : (
        <>
          <ul className="list">
            {data.map((a) => (
              <li key={a.id} className="card">
                <b>{LABEL[a.action] ?? a.action}</b> <span className="ltr">{a.target}</span>
                {a.detail && <div className="muted small">{a.detail}</div>}
                <div className="muted small">{a.admin} · {faDateTime(a.createdAt)}</div>
              </li>
            ))}
          </ul>
          {data.length === 0 && <p className="muted">هنوز موردی ثبت نشده.</p>}
          <div className="row-2">
            <button className="btn btn-ghost" disabled={page <= 1} onClick={() => setPage(page - 1)}>قبلی</button>
            <button className="btn btn-ghost" disabled={data.length < 30} onClick={() => setPage(page + 1)}>بعدی</button>
          </div>
        </>
      )}
    </>
  );
}
