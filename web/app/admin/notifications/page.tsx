'use client';

import { AdminHeader } from '@/components/admin';
import { useState } from 'react';
import { api, errorText } from '@/lib/api';
import { faDateTime, faNum } from '@/lib/format';
import { ErrorBox, Skeleton, useLoad, useToast } from '@/components/ui';

interface Row { id: string; title: string; body: string; audience: string; target: string | null; createdAt: string; reads: number }
const AUD: Record<string, string> = { all: 'همه کاربران', active: 'کاربران با اشتراک فعال', nosub: 'کاربران بدون اشتراک', user: 'یک کاربر خاص' };

export default function AdminNotifications() {
  const { toast } = useToast();
  const { data, loading, error, reload } = useLoad(() => api<Row[]>('/api/admin/notifications'));
  const [title, setTitle] = useState('');
  const [body, setBody] = useState('');
  const [audience, setAudience] = useState('all');
  const [phone, setPhone] = useState('');
  const [busy, setBusy] = useState(false);

  async function send() {
    setBusy(true);
    try {
      await api('/api/admin/notifications', { method: 'POST', body: { title, body, audience, phone: audience === 'user' ? phone : null } });
      toast('اعلان ارسال شد'); setTitle(''); setBody(''); setPhone(''); reload();
    } catch (e) { toast(errorText(e), 'err'); } finally { setBusy(false); }
  }

  return (
    <>
      <AdminHeader title="اعلان‌ها" sub="پیام داخل برنامه؛ کاربر در «تنظیمات ← اعلان‌ها» می‌بیند." />
      <section className="card stack">
        <div className="field"><label htmlFor="nt">عنوان</label><input id="nt" className="input" value={title} onChange={(e) => setTitle(e.target.value)} maxLength={150} /></div>
        <div className="field"><label htmlFor="nb">متن</label><textarea id="nb" className="textarea" rows={4} value={body} onChange={(e) => setBody(e.target.value)} maxLength={2000} /></div>
        <div className="field"><label htmlFor="na">مخاطب</label>
          <select id="na" className="select" value={audience} onChange={(e) => setAudience(e.target.value)}>{Object.entries(AUD).map(([k, l]) => <option key={k} value={k}>{l}</option>)}</select></div>
        {audience === 'user' && <div className="field"><label htmlFor="np">موبایل کاربر</label><input id="np" className="input ltr" inputMode="tel" value={phone} onChange={(e) => setPhone(e.target.value)} placeholder="09123456789" /></div>}
        <button className="btn btn-primary" disabled={busy || !title.trim() || !body.trim()} onClick={send}>{busy ? 'در حال ارسال…' : 'ارسال فوری'}</button>
      </section>
      <h3>تاریخچه</h3>
      {loading ? <Skeleton h={70} n={3} /> : error || !data ? <ErrorBox text={error ?? 'خطا'} onRetry={reload} /> : (
        <ul className="list">
          {data.map((n) => (
            <li key={n.id} className="card">
              <b>{n.title}</b>
              <div style={{ whiteSpace: 'pre-wrap' }}>{n.body}</div>
              <div className="muted small">{AUD[n.audience]}{n.target ? ` (${n.target})` : ''} · {faDateTime(n.createdAt)} · خوانده‌شده: {faNum(n.reads)}</div>
            </li>
          ))}
          {data.length === 0 && <p className="muted">هنوز اعلانی نفرستاده‌ای.</p>}
        </ul>
      )}
    </>
  );
}
