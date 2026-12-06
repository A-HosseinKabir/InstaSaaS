'use client';

import { useEffect, useState } from 'react';
import { api } from '@/lib/api';
import { faDateTime } from '@/lib/format';
import type { Paged } from '@/lib/types';
import { AdminHeader, Badge, DataGrid, useDebounced, type Col } from '@/components/admin';
import { useLoad } from '@/components/ui';

interface Row { id: string; phone: string | null; name: string | null; subject: string; status: string; createdAt: string; lastActivity: string }
const TICKET_ST: Record<string, [string, 'warn' | 'brand' | 'ok' | '']> = { Open: ['باز', 'warn'], InReview: ['در حال بررسی', 'brand'], Answered: ['پاسخ داده شده', 'ok'], Closed: ['بسته', ''] };

export default function AdminTickets() {
  const [status, setStatus] = useState('');
  const [q, setQ] = useState('');
  const term = useDebounced(q);
  const [page, setPage] = useState(1);
  useEffect(() => { setPage(1); }, [status, term]);
  const { data, loading, error, reload } = useLoad(() => api<Paged<Row>>(`/api/admin/tickets?status=${status}&q=${encodeURIComponent(term)}&page=${page}`), [status, term, page]);

  const cols: Col<Row>[] = [
    { key: 's', head: 'موضوع', cell: (t) => <b>{t.subject}</b> },
    { key: 'u', head: 'کاربر', cell: (t) => <span>{t.name ?? ''} <span className="ltr muted">{t.phone}</span></span> },
    { key: 'st', head: 'وضعیت', cell: (t) => <Badge tone={TICKET_ST[t.status]?.[1]}>{TICKET_ST[t.status]?.[0] ?? t.status}</Badge> },
    { key: 'c', head: 'ثبت', cell: (t) => faDateTime(t.createdAt) },
    { key: 'a', head: 'آخرین فعالیت', cell: (t) => faDateTime(t.lastActivity) },
  ];

  return (
    <>
      <AdminHeader title="تیکت‌ها" sub={data ? `${data.total} تیکت` : undefined} />
      <DataGrid title="لیست تیکت‌ها" cols={cols} rows={data?.items} rowKey={(t) => t.id} href={(t) => `/admin/tickets/${t.id}`}
        loading={loading} error={error} onRetry={reload} page={page} total={data?.total} pageSize={data?.pageSize} onPage={setPage}
        toolbar={<>
          <input className="input" placeholder="جستجو: موضوع، کاربر یا شناسه" value={q} onChange={(e) => setQ(e.target.value)} aria-label="جستجو" />
          <select className="select" value={status} onChange={(e) => setStatus(e.target.value)} aria-label="وضعیت">
            <option value="">همهٔ وضعیت‌ها</option>{Object.entries(TICKET_ST).map(([k, [l]]) => <option key={k} value={k}>{l}</option>)}
          </select>
        </>} />
    </>
  );
}
