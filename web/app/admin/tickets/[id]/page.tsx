'use client';

import { useParams } from 'next/navigation';
import { useState } from 'react';
import { api, errorText } from '@/lib/api';
import { faDateTime } from '@/lib/format';
import { AdminHeader, Avatar, Badge } from '@/components/admin';
import { ErrorBox, Skeleton, useLoad, useToast } from '@/components/ui';

interface Detail { id: string; subject: string; status: string; user: { phone: string; name: string | null } | null; messages: { id: string; fromStaff: boolean; body: string; createdAt: string }[] }
const ST: Record<string, string> = { Open: 'باز', InReview: 'در حال بررسی', Answered: 'پاسخ داده شده', Closed: 'بسته' };

export default function AdminTicketPage() {
  const { id } = useParams<{ id: string }>();
  const { toast } = useToast();
  const { data: d, loading, error, reload } = useLoad(() => api<Detail>(`/api/admin/tickets/${id}`), [id]);
  const [reply, setReply] = useState('');
  const [busy, setBusy] = useState(false);

  async function act(fn: () => Promise<unknown>, ok: string) {
    setBusy(true);
    try { await fn(); toast(ok); setReply(''); reload(); } catch (e) { toast(errorText(e), 'err'); } finally { setBusy(false); }
  }

  if (loading) return <><AdminHeader title="تیکت" crumbs={[['تیکت‌ها', '/admin/tickets']]} /><Skeleton h={100} n={3} /></>;
  if (error || !d) return <ErrorBox text={error ?? 'خطا'} onRetry={reload} />;

  return (
    <>
      <AdminHeader title={d.subject} crumbs={[['تیکت‌ها', '/admin/tickets'], ['جزئیات']]}
        action={<select className="select" value={d.status} aria-label="وضعیت" disabled={busy} style={{ minWidth: 160 }}
          onChange={(e) => act(() => api(`/api/admin/tickets/${d.id}/status`, { method: 'POST', body: { status: e.target.value } }), 'وضعیت تغییر کرد')}>
          {Object.entries(ST).map(([k, l]) => <option key={k} value={k}>{l}</option>)}
        </select>} />
      <div className="profile">
        <aside className="profile-side">
          <section className="card stack" style={{ alignItems: 'center', textAlign: 'center' }}>
            <Avatar name={d.user?.name ?? d.user?.phone ?? '؟'} size={56} />
            <b>{d.user?.name ?? 'بدون نام'}</b>
            <span className="ltr muted">{d.user?.phone}</span>
            <Badge tone={d.status === 'Open' ? 'warn' : d.status === 'Answered' ? 'ok' : 'brand'}>{ST[d.status] ?? d.status}</Badge>
          </section>
        </aside>
        <div className="profile-main">
          <section className="card stack">
            {d.messages.map((m) => (
              <div key={m.id} className="card" style={m.fromStaff ? { background: 'var(--brand-soft)' } : undefined}>
                <div className="muted small">{m.fromStaff ? 'پشتیبانی' : 'کاربر'} · {faDateTime(m.createdAt)}</div>
                <div style={{ whiteSpace: 'pre-wrap' }}>{m.body}</div>
              </div>
            ))}
          </section>
          {d.status !== 'Closed' && (
            <section className="card stack">
              <h3>پاسخ</h3>
              <textarea className="textarea" rows={4} placeholder="پاسخ…" value={reply} onChange={(e) => setReply(e.target.value)} aria-label="پاسخ" />
              <div className="row" style={{ gap: 8 }}>
                <button className="btn btn-primary" disabled={busy || !reply.trim()} onClick={() => act(() => api(`/api/admin/tickets/${d.id}/reply`, { method: 'POST', body: { message: reply } }), 'پاسخ ارسال شد')}>ارسال پاسخ</button>
                <button className="btn btn-ghost" disabled={busy} onClick={() => act(() => api(`/api/admin/tickets/${d.id}/status`, { method: 'POST', body: { status: 'Closed' } }), 'تیکت بسته شد')}>بستن تیکت</button>
              </div>
            </section>
          )}
        </div>
      </div>
    </>
  );
}
