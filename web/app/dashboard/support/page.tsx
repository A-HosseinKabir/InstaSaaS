'use client';

import { useState } from 'react';
import { api, errorText } from '@/lib/api';
import { faDateTime } from '@/lib/format';
import type { TicketDetail, TicketRow } from '@/lib/types';
import { IconPlus } from '@/components/icons';
import { Empty, ErrorBox, PageHeader, Sheet, Skeleton, useLoad, useToast } from '@/components/ui';

const STATUS: Record<TicketRow['status'], { text: string; cls: string }> = {
  Open: { text: 'باز', cls: 'badge-warn' }, Answered: { text: 'پاسخ داده شد', cls: 'badge-ok' }, Closed: { text: 'بسته', cls: '' }, InReview: { text: 'در حال بررسی', cls: 'badge-warn' },
};

export default function SupportPage() {
  const { toast } = useToast();
  const { data, loading, error, reload } = useLoad(() => api<TicketRow[]>('/api/tickets'));
  const [openNew, setOpenNew] = useState(false);
  const [subject, setSubject] = useState('');
  const [message, setMessage] = useState('');
  const [busy, setBusy] = useState(false);
  const [detail, setDetail] = useState<TicketDetail | null>(null);
  const [reply, setReply] = useState('');

  async function create() {
    setBusy(true);
    try { await api('/api/tickets', { method: 'POST', body: { subject, message } }); toast('تیکت ثبت شد'); setOpenNew(false); setSubject(''); setMessage(''); reload(); }
    catch (e) { toast(errorText(e), 'err'); }
    finally { setBusy(false); }
  }
  async function show(id: string) {
    try { setDetail(await api<TicketDetail>(`/api/tickets/${id}`)); setReply(''); } catch (e) { toast(errorText(e), 'err'); }
  }
  async function send() {
    if (!detail || !reply.trim()) return;
    setBusy(true);
    try { await api(`/api/tickets/${detail.id}/messages`, { method: 'POST', body: { message: reply } }); setReply(''); await show(detail.id); reload(); }
    catch (e) { toast(errorText(e), 'err'); }
    finally { setBusy(false); }
  }
  async function close() {
    if (!detail) return;
    try { await api(`/api/tickets/${detail.id}/close`, { method: 'POST' }); setDetail(null); reload(); } catch (e) { toast(errorText(e), 'err'); }
  }

  return (
    <>
      <PageHeader title="پشتیبانی" sub="سؤال یا مشکلت را برای ما بنویس."
        action={<button className="btn btn-primary btn-sm" onClick={() => setOpenNew(true)}><IconPlus style={{ width: 18, height: 18 }} /> تیکت جدید</button>} />

      {loading ? <Skeleton h={70} n={3} /> : error || !data ? <ErrorBox text={error ?? 'خطا'} onRetry={reload} /> :
        data.length === 0 ? <Empty title="تیکتی نداری" text="اگر سؤالی داری یا چیزی درست کار نمی‌کند، یک تیکت بساز." /> : (
          <ul className="list">
            {data.map((t) => (
              <li key={t.id}>
                <button className="card menu-item" style={{ width: '100%', textAlign: 'start' }} onClick={() => show(t.id)}>
                  <span className="grow"><b>{t.subject}</b><br /><span className="muted small">{faDateTime(t.updatedAt)}</span></span>
                  <span className={`badge ${STATUS[t.status].cls}`}>{STATUS[t.status].text}</span>
                </button>
              </li>
            ))}
          </ul>
        )}

      <Sheet open={openNew} onClose={() => setOpenNew(false)} title="تیکت جدید"
        footer={<button className="btn btn-primary btn-block" disabled={busy || !subject.trim() || !message.trim()} onClick={create}>{busy ? 'کمی صبر کن…' : 'ثبت تیکت'}</button>}>
        <div className="field"><label htmlFor="ts">عنوان</label><input id="ts" className="input" maxLength={150} value={subject} onChange={(e) => setSubject(e.target.value)} /></div>
        <div className="field"><label htmlFor="tm">توضیح</label><textarea id="tm" className="textarea" maxLength={4000} value={message} onChange={(e) => setMessage(e.target.value)} /></div>
      </Sheet>

      <Sheet open={!!detail} onClose={() => setDetail(null)} title={detail?.subject ?? ''}
        footer={detail && detail.status !== 'Closed' ? (
          <div className="stack" style={{ gap: 10 }}>
            <textarea className="textarea" style={{ minHeight: 70 }} placeholder="پاسخ…" value={reply} onChange={(e) => setReply(e.target.value)} />
            <div className="row-2">
              <button className="btn btn-ghost" onClick={close}>بستن تیکت</button>
              <button className="btn btn-primary" disabled={busy || !reply.trim()} onClick={send}>ارسال</button>
            </div>
          </div>) : undefined}>
        <div className="chat">
          {detail?.messages.map((m) => (
            <div key={m.id} className={`msg ${m.fromStaff ? 'msg-in' : 'msg-out'}`}>{m.body}<div className="small" style={{ opacity: .7, marginTop: 4 }}>{m.fromStaff ? 'پشتیبانی' : 'شما'} · {faDateTime(m.createdAt)}</div></div>
          ))}
        </div>
      </Sheet>
    </>
  );
}
