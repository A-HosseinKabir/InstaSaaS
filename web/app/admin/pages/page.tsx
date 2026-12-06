'use client';

import { useEffect, useState } from 'react';
import { api } from '@/lib/api';
import { faDate, faDateTime, faNum } from '@/lib/format';
import type { Paged } from '@/lib/types';
import { AdminHeader, Badge, DataGrid, PAGE_STATUS, useDebounced, type Col } from '@/components/admin';
import { useLoad } from '@/components/ui';

interface Row { id: string; username: string; instagramUserId: string; createdAt: string; status: string; lastActivity: string | null; ownerId: string | null; ownerPhone: string | null; ownerName: string | null }
const pageTone = (s: string): 'ok' | 'err' | 'warn' => (PAGE_STATUS[s]?.[1] === 'badge-ok' ? 'ok' : PAGE_STATUS[s]?.[1] === 'badge-err' ? 'err' : 'warn');

export default function AdminPages() {
  const [status, setStatus] = useState('');
  const [q, setQ] = useState('');
  const term = useDebounced(q);
  const [page, setPage] = useState(1);
  useEffect(() => { setPage(1); }, [status, term]);
  const { data, loading, error, reload } = useLoad(() => api<Paged<Row>>(`/api/admin/pages?status=${status}&q=${encodeURIComponent(term)}&page=${page}`), [status, term, page]);

  const cols: Col<Row>[] = [
    { key: 'p', head: 'پیج', cell: (p) => <b className="ltr">@{p.username}</b> },
    { key: 'o', head: 'مالک', cell: (p) => <span>{p.ownerName ?? ''} <span className="ltr muted">{p.ownerPhone}</span></span> },
    { key: 's', head: 'وضعیت', cell: (p) => <Badge tone={pageTone(p.status)}>{PAGE_STATUS[p.status]?.[0] ?? p.status}</Badge> },
    { key: 'c', head: 'تاریخ اتصال', cell: (p) => faDate(p.createdAt) },
    { key: 'a', head: 'آخرین فعالیت', cell: (p) => p.lastActivity ? faDateTime(p.lastActivity) : '—' },
  ];

  return (
    <>
      <AdminHeader title="پیج‌های متصل" sub={data ? `${faNum(data.total)} پیج` : undefined} />
      <DataGrid title="لیست پیج‌ها" cols={cols} rows={data?.items} rowKey={(p) => p.id} href={(p) => `/admin/pages/${p.id}`}
        loading={loading} error={error} onRetry={reload} page={page} total={data?.total} pageSize={data?.pageSize} onPage={setPage}
        toolbar={<>
          <input className="input" placeholder="نام پیج، شناسه یا کاربر" value={q} onChange={(e) => setQ(e.target.value)} aria-label="جستجو" />
          <select className="select" value={status} onChange={(e) => setStatus(e.target.value)} aria-label="وضعیت">
            <option value="">همهٔ وضعیت‌ها</option><option value="Connected">متصل</option><option value="Disconnected">قطع</option><option value="Problem">مشکل‌دار</option>
          </select>
        </>} />
    </>
  );
}
