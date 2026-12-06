'use client';

import { useEffect, useState } from 'react';
import { api } from '@/lib/api';
import { faDate, faNum } from '@/lib/format';
import type { Paged } from '@/lib/types';
import { AdminHeader, Avatar, Badge, DataGrid, SUB_STATUS, useDebounced, type Col } from '@/components/admin';
import { useLoad } from '@/components/ui';

interface Row { tenantId: string; userId: string; phone: string; name: string | null; plan: string | null; status: string; expireDate: string | null; daysLeft: number | null }
const FILTERS: [string, string][] = [['', 'همه'], ['active', 'فعال'], ['expiring', 'نزدیک انقضا (۷ روز)'], ['expired', 'منقضی'], ['pending', 'در انتظار پرداخت']];

export default function AdminSubscriptions() {
  const [filter, setFilter] = useState('');
  const [q, setQ] = useState('');
  const term = useDebounced(q);
  const [page, setPage] = useState(1);
  useEffect(() => { setPage(1); }, [filter, term]);
  const { data, loading, error, reload } = useLoad(() => api<Paged<Row>>(`/api/admin/subscriptions?filter=${filter}&q=${encodeURIComponent(term)}&page=${page}`), [filter, term, page]);

  const cols: Col<Row>[] = [
    { key: 'u', head: 'کاربر', cell: (r) => <span className="cellu"><Avatar name={r.name ?? r.phone} /><span><b>{r.name ?? 'بدون نام'}</b><small className="ltr" style={{ textAlign: 'start' }}>{r.phone}</small></span></span> },
    { key: 'p', head: 'پلن', cell: (r) => r.plan ?? <span className="muted">بدون پلن</span> },
    { key: 's', head: 'وضعیت', cell: (r) => <Badge tone={r.status === 'Active' ? 'ok' : r.status === 'Trial' ? 'brand' : 'warn'}>{SUB_STATUS[r.status] ?? r.status}</Badge> },
    { key: 'e', head: 'انقضا', cell: (r) => faDate(r.expireDate) },
    { key: 'd', head: 'مانده', cell: (r) => r.daysLeft == null ? '—' : r.daysLeft >= 0 ? `${faNum(r.daysLeft)} روز` : <span style={{ color: 'var(--err, #c62828)' }}>{faNum(-r.daysLeft)} روز پیش</span> },
  ];

  return (
    <>
      <AdminHeader title="اشتراک‌ها" sub="برای تمدید، تغییر پلن یا لغو روی ردیف بزن تا صفحهٔ کاربر باز شود." />
      <DataGrid title="لیست اشتراک‌ها" cols={cols} rows={data?.items} rowKey={(r) => r.tenantId} href={(r) => `/admin/users/${r.userId}`}
        loading={loading} error={error} onRetry={reload} page={page} total={data?.total} pageSize={data?.pageSize} onPage={setPage}
        toolbar={<>
          <input className="input" placeholder="نام یا موبایل" value={q} onChange={(e) => setQ(e.target.value)} aria-label="جستجو" />
          <select className="select" value={filter} onChange={(e) => setFilter(e.target.value)} aria-label="فیلتر">{FILTERS.map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select>
        </>} />
    </>
  );
}
