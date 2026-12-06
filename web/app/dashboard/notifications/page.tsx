'use client';

import { useEffect } from 'react';
import { api } from '@/lib/api';
import { faDateTime } from '@/lib/format';
import { Empty, ErrorBox, PageHeader, Skeleton, useLoad } from '@/components/ui';

interface Item { id: string; title: string; body: string; createdAt: string; read: boolean }

export default function NotificationsPage() {
  const { data, loading, error, reload } = useLoad(() => api<{ unread: number; items: Item[] }>('/api/notifications'));
  // Opening the list counts as reading it (the "new" marks stay visible for this visit).
  useEffect(() => { if (data && data.unread > 0) void api('/api/notifications/read-all', { method: 'POST' }).catch(() => undefined); }, [data]);

  return (
    <>
      <PageHeader title="اعلان‌ها" sub="پیام‌هایی که مدیریت برایت فرستاده" back="/dashboard/settings" />
      {loading ? <Skeleton h={80} n={3} /> : error || !data ? <ErrorBox text={error ?? 'خطا'} onRetry={reload} /> : data.items.length === 0
        ? <Empty title="اعلانی نداری" text="وقتی خبر تازه‌ای باشد، همین‌جا نشان داده می‌شود." />
        : (
          <ul className="list">
            {data.items.map((n) => (
              <li key={n.id} className="card stack">
                <div className="row" style={{ justifyContent: 'space-between', gap: 8 }}>
                  <b>{n.title}</b>
                  {!n.read && <span className="badge badge-brand">جدید</span>}
                </div>
                <p style={{ whiteSpace: 'pre-wrap' }}>{n.body}</p>
                <span className="muted small">{faDateTime(n.createdAt)}</span>
              </li>
            ))}
          </ul>
        )}
    </>
  );
}
