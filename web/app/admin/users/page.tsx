'use client';

import { useEffect, useState } from 'react';
import { useRouter } from 'next/navigation';
import { api } from '@/lib/api';
import { faDate, faDateTime, faNum } from '@/lib/format';
import type { AdminUserRow, Paged } from '@/lib/types';
import { AdminHeader, Avatar, Badge, DataGrid, SUB_STATUS, useDebounced, type Col } from '@/components/admin';
import { useLoad } from '@/components/ui';

const FILTERS: [string, string][] = [['', 'همهٔ کاربران'], ['active', 'فعال'], ['blocked', 'مسدود'], ['nosub', 'بدون اشتراک'], ['expired', 'اشتراک منقضی']];

export default function AdminUsers() {
  const router = useRouter();
  const [q, setQ] = useState('');
  const term = useDebounced(q);
  const [filter, setFilter] = useState('');
  const [sort, setSort] = useState('new');
  const [page, setPage] = useState(1);
  useEffect(() => { setPage(1); }, [term, filter, sort]);
  // old links used ?open=<id>
  useEffect(() => { const o = new URLSearchParams(window.location.search).get('open'); if (o) router.replace(`/admin/users/${o}`); }, [router]);
  const { data, loading, error, reload } = useLoad(() => api<Paged<AdminUserRow>>(`/api/admin/users?q=${encodeURIComponent(term)}&filter=${filter}&sort=${sort}&page=${page}`), [term, filter, sort, page]);

  const cols: Col<AdminUserRow>[] = [
    { key: 'u', head: 'کاربر', cell: (u) => (
      <span className="cellu"><Avatar name={u.name ?? u.phone} /><span><b>{u.name ?? 'بدون نام'}</b><small className="ltr" style={{ textAlign: 'start' }}>{u.phone}</small></span></span>
    ) },
    { key: 'p', head: 'پلن', cell: (u) => u.plan ?? <span className="muted">بدون پلن</span> },
    { key: 's', head: 'اشتراک', cell: (u) => u.status ? <Badge tone={u.status === 'Active' ? 'ok' : u.status === 'Trial' ? 'brand' : 'warn'}>{SUB_STATUS[u.status] ?? u.status}</Badge> : '—' },
    { key: 'e', head: 'انقضا', cell: (u) => u.expireDate ? faDate(u.expireDate) : '—' },
    { key: 'g', head: 'پیج', cell: (u) => faNum(u.pages) },
    { key: 'c', head: 'عضویت', cell: (u) => faDate(u.createdAt) },
    { key: 'a', head: 'آخرین فعالیت', cell: (u) => u.lastActiveAt ? faDateTime(u.lastActiveAt) : '—' },
    { key: 'st', head: 'حساب', cell: (u) => u.isBlocked ? <Badge tone="err">مسدود</Badge> : <Badge tone="ok">فعال</Badge> },
  ];

  return (
    <>
      <AdminHeader title="کاربران" sub="همهٔ کاربران ثبت‌نام‌شده؛ برای دیدن جزئیات روی ردیف بزن." />
      <DataGrid
        title="لیست کاربران" cols={cols} rows={data?.items} rowKey={(u) => u.id} href={(u) => `/admin/users/${u.id}`}
        loading={loading} error={error} onRetry={reload} page={page} total={data?.total} pageSize={data?.pageSize} onPage={setPage}
        toolbar={<>
          <input className="input" placeholder="جستجو: نام، موبایل یا شناسه" value={q} onChange={(e) => setQ(e.target.value)} aria-label="جستجو" />
          <select className="select" value={filter} onChange={(e) => setFilter(e.target.value)} aria-label="فیلتر">{FILTERS.map(([v, l]) => <option key={v} value={v}>{l}</option>)}</select>
          <select className="select" value={sort} onChange={(e) => setSort(e.target.value)} aria-label="مرتب‌سازی"><option value="new">جدیدترین ثبت‌نام</option><option value="old">قدیمی‌ترین ثبت‌نام</option></select>
        </>}
      />
    </>
  );
}
