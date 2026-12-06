'use client';

import { useEffect, useState } from 'react';
import { api } from '@/lib/api';
import { faDateTime, faNum } from '@/lib/format';
import type { AdminPayment, Paged } from '@/lib/types';
import { AdminHeader, Badge, DataGrid, useDebounced, type Col } from '@/components/admin';
import { useLoad } from '@/components/ui';

const PAY_ST: Record<string, [string, 'ok' | 'warn' | 'err']> = { Paid: ['موفق', 'ok'], Pending: ['در انتظار', 'warn'], Failed: ['ناموفق', 'err'] };
interface Summary { todayToman: number; monthToman: number; totalToman: number; successCount: number; failedCount: number; unactivatedCount: number }

export default function AdminPayments() {
  const [status, setStatus] = useState('');
  const [q, setQ] = useState('');
  const term = useDebounced(q);
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [page, setPage] = useState(1);
  useEffect(() => { setPage(1); }, [status, term, from, to]);
  const { data, loading, error, reload } = useLoad(() => api<Paged<AdminPayment> & { summary: Summary }>(`/api/admin/payments?status=${status}&q=${encodeURIComponent(term)}&from=${from}&to=${to}&page=${page}`), [status, term, from, to, page]);
  const tm = (n: number) => `${faNum(n)} تومان`;

  const cols: Col<AdminPayment>[] = [
    { key: 'a', head: 'مبلغ', cell: (p) => <b>{tm(p.amountToman)}</b> },
    { key: 'u', head: 'کاربر', cell: (p) => <span>{p.name ?? ''} <span className="ltr muted">{p.phone}</span></span> },
    { key: 'p', head: 'پلن', cell: (p) => p.plan ?? '—' },
    { key: 'd', head: 'تخفیف', cell: (p) => p.discountToman > 0 ? <span>{tm(p.discountToman)}{p.coupon ? <small className="muted"> ({p.coupon})</small> : null}</span> : '—' },
    { key: 's', head: 'وضعیت', cell: (p) => <Badge tone={PAY_ST[p.status]?.[1]}>{PAY_ST[p.status]?.[0] ?? p.status}</Badge> },
    { key: 't', head: 'تاریخ', cell: (p) => faDateTime(p.createdAt) },
    { key: 'k', head: 'کد پیگیری', cell: (p) => <span className="ltr muted">{p.track ?? '—'}</span> },
  ];

  return (
    <>
      <AdminHeader title="تراکنش‌ها" sub="پرداخت‌های درگاه و فعال‌سازی اشتراک" />
      {data && (
        <div className="admin-tiles">
          {([['درآمد امروز', tm(data.summary.todayToman)], ['درآمد ماه جاری', tm(data.summary.monthToman)], ['درآمد کل', tm(data.summary.totalToman)], ['پرداخت موفق', faNum(data.summary.successCount)], ['پرداخت ناموفق', faNum(data.summary.failedCount)]] as [string, string][]).map(([l, v]) => (
            <div key={l} className="card"><div className="muted small">{l}</div><div className="admin-n">{v}</div></div>
          ))}
        </div>
      )}
      {data && data.summary.unactivatedCount > 0 && (
        <section className="card row" style={{ justifyContent: 'space-between', gap: 12, flexWrap: 'wrap', borderColor: 'var(--coral)' }}>
          <div><h3>{faNum(data.summary.unactivatedCount)} پرداخت موفق، اشتراک فعال نشده</h3><p className="muted small">پول دریافت شده ولی اشتراک مشتری شروع نشده. هر مورد را باز کن و «فعال‌سازی اشتراک» را بزن.</p></div>
          <button className="btn btn-sm" onClick={() => setStatus('unactivated')}>نمایش این موارد</button>
        </section>
      )}
      <DataGrid title="لیست تراکنش‌ها" cols={cols} rows={data?.items} rowKey={(p) => p.id} href={(p) => `/admin/payments/${p.id}`}
        loading={loading} error={error} onRetry={reload} page={page} total={data?.total} pageSize={data?.pageSize} onPage={setPage}
        toolbar={<>
          <input className="input" placeholder="نام، موبایل، شناسه یا کد پیگیری" value={q} onChange={(e) => setQ(e.target.value)} aria-label="جستجو" />
          <select className="select" value={status} onChange={(e) => setStatus(e.target.value)} aria-label="وضعیت">
            <option value="">همهٔ وضعیت‌ها</option><option value="Paid">موفق</option><option value="Failed">ناموفق</option><option value="Pending">در انتظار</option><option value="unactivated">پرداخت‌شده بدون فعال‌سازی</option>
          </select>
          <input type="date" className="input ltr" value={from} onChange={(e) => setFrom(e.target.value)} aria-label="از تاریخ" />
          <input type="date" className="input ltr" value={to} onChange={(e) => setTo(e.target.value)} aria-label="تا تاریخ" />
        </>} />
    </>
  );
}
