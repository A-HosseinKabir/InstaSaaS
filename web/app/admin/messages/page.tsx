'use client';

import { useEffect, useState } from 'react';
import { api, errorText } from '@/lib/api';
import { faDateTime, faNum } from '@/lib/format';
import type { Paged } from '@/lib/types';
import { AdminHeader, Badge, DataGrid, Tabs, useDebounced, type Col } from '@/components/admin';
import { ConfirmSheet, ErrorBox, Skeleton, useLoad, useToast } from '@/components/ui';

interface Sys { emergencyStop: boolean; stoppedAt: string | null; stoppedBy: string | null; stoppedReason: string | null; activeAutomations: number; okToday: number; failedToday: number; skippedToday: number; queued: number; queueErrors: number }
interface Row { id: string; user: string | null; page: string | null; type: string; status: string; time: string; error: string | null }
interface QRow { id: number; kind: string; page: string | null; createdAt: string; availableAt: string; lastAttemptAt: string | null; attempts: number; error: string | null }
interface QPage extends Paged<QRow> { counts: { pending: number; processing: number; failed: number; cancelled: number }; maxAttempts: number }
const ST: Record<string, [string, 'ok' | 'err' | 'warn' | '']> = { ok: ['موفق', 'ok'], error: ['ناموفق', 'err'], skipped: ['ردشده', 'warn'], queued: ['در صف', ''] };
const TYPE: Record<string, string> = { Dm: 'دایرکت', Comment: 'کامنت' };
const KIND: Record<string, string> = { IncomingEvent: 'پیام/کامنت ورودی', EchoEvent: 'پیام خروجی', FollowResult: 'نتیجهٔ فالو', PostbackEvent: 'کلیک دکمه', ActionResultEvent: 'نتیجهٔ عملیات', PublicReply: 'پاسخ عمومی کامنت' };

export default function AdminMessages() {
  const { toast } = useToast();
  const sys = useLoad(() => api<Sys>('/api/admin/system'));
  const [tab, setTab] = useState('log');
  const [confirm, setConfirm] = useState(false);
  const [busy, setBusy] = useState(false);
  const [reason, setReason] = useState('');
  const s = sys.data;

  async function setStop(stop: boolean) {
    setBusy(true);
    try { await api('/api/admin/emergency-stop', { method: 'POST', body: { stop, reason } }); toast(stop ? 'ارسال خودکار متوقف شد' : 'ارسال خودکار دوباره فعال شد'); setConfirm(false); setReason(''); sys.reload(); }
    catch (e) { toast(errorText(e), 'err'); } finally { setBusy(false); }
  }

  return (
    <>
      <AdminHeader title="پیام‌ها و اتوماسیون" sub="توقف اضطراری، صف پردازش و لاگ پیام‌ها" />
      {sys.loading ? <Skeleton h={100} /> : sys.error || !s ? <ErrorBox text={sys.error ?? 'خطا'} onRetry={sys.reload} /> : (
        <>
          <section className="card stack" style={s.emergencyStop ? { borderColor: 'var(--coral)' } : undefined}>
            <div className="row" style={{ justifyContent: 'space-between', gap: 8, flexWrap: 'wrap' }}>
              <div>
                <h3>ارسال خودکار سراسری: {s.emergencyStop ? 'متوقف' : 'فعال'}</h3>
                <p className="muted small">
                  {s.emergencyStop ? `از ${s.stoppedAt ? faDateTime(s.stoppedAt) : '—'} توسط ${s.stoppedBy ?? '—'}${s.stoppedReason ? ` (علت: ${s.stoppedReason})` : ''}. پیام‌های ورودی ذخیره می‌شوند ولی هیچ پاسخ خودکاری ارسال نمی‌شود؛ پیام‌هایی که قبلاً ارسال شده‌اند تغییری نمی‌کنند.` : 'اگر مشکل گسترده‌ای پیش آمد، با این دکمه همهٔ پاسخ‌های خودکار متوقف می‌شود. برای توقف فقط یک پیج یا یک اتوماسیون، از صفحهٔ همان پیج استفاده کن.'}
                </p>
              </div>
              {s.emergencyStop
                ? <button className="btn btn-primary" disabled={busy || reason.trim().length < 3} title="علت را در کادر زیر بنویس" onClick={() => setStop(false)}>فعال‌سازی مجدد</button>
                : <button className="btn" style={{ background: 'var(--coral)', color: '#fff' }} onClick={() => setConfirm(true)}>توقف اضطراری</button>}
            </div>
          </section>
          <div className="admin-tiles">
            {([['اتوماسیون فعال', s.activeAutomations], ['موفق امروز', s.okToday], ['ناموفق امروز', s.failedToday], ['ردشده امروز', s.skippedToday], ['در صف', s.queued], ['خطای صف', s.queueErrors]] as [string, number][]).map(([l, n]) => (
              <div key={l} className="card"><div className="muted small">{l}</div><div className="admin-n">{faNum(n)}</div></div>
            ))}
          </div>
        </>
      )}
      <Tabs value={tab} onChange={setTab} tabs={[['log', 'لاگ پیام‌ها'], ['queue', 'صف پردازش']]} />
      {tab === 'log' ? <LogGrid /> : <QueueGrid onChanged={sys.reload} />}
      {s?.emergencyStop && (
        <div className="field"><label htmlFor="rs">علت فعال‌سازی مجدد</label><input id="rs" className="input" maxLength={200} value={reason} onChange={(e) => setReason(e.target.value)} /></div>
      )}
      <ConfirmSheet open={confirm} onClose={() => setConfirm(false)} busy={busy} danger title="ارسال خودکار سراسری متوقف شود؟"
        text="تا وقتی دوباره فعالش نکنی، هیچ پاسخ خودکاری (دایرکت، کامنت و پیگیری) برای هیچ کاربری ارسال نمی‌شود. زمان و نام تو ثبت می‌شود." confirmLabel="توقف کن" onConfirm={() => reason.trim().length >= 3 ? setStop(true) : toast('علت را بنویس (حداقل ۳ حرف)', 'err')}>
        <div className="field"><label htmlFor="rs2">علت توقف</label><input id="rs2" className="input" maxLength={200} value={reason} onChange={(e) => setReason(e.target.value)} /></div>
      </ConfirmSheet>
    </>
  );
}

function LogGrid() {
  const [status, setStatus] = useState('');
  const [q, setQ] = useState('');
  const term = useDebounced(q);
  const [from, setFrom] = useState('');
  const [to, setTo] = useState('');
  const [page, setPage] = useState(1);
  useEffect(() => { setPage(1); }, [status, term, from, to]);
  const list = useLoad(() => api<Paged<Row>>(`/api/admin/messages?status=${status}&q=${encodeURIComponent(term)}&from=${from}&to=${to}&page=${page}`), [status, term, from, to, page]);
  const cols: Col<Row>[] = [
    { key: 't', head: 'زمان', cell: (m) => faDateTime(m.time) },
    { key: 'p', head: 'پیج', cell: (m) => <span className="ltr">@{m.page ?? '—'}</span> },
    { key: 'u', head: 'کاربر', cell: (m) => m.user ? <span className="ltr">{m.user}</span> : '—' },
    { key: 'y', head: 'نوع', cell: (m) => TYPE[m.type] ?? m.type },
    { key: 's', head: 'وضعیت', cell: (m) => <Badge tone={ST[m.status]?.[1]}>{ST[m.status]?.[0] ?? m.status}</Badge> },
    { key: 'e', head: 'خطا / دلیل', cell: (m) => <span className="muted">{m.error ?? '—'}</span> },
  ];
  return (
    <DataGrid title="لاگ پیام‌های پردازش‌شده" cols={cols} rows={list.data?.items} rowKey={(m) => m.id} loading={list.loading} error={list.error} onRetry={list.reload}
      page={page} total={list.data?.total} pageSize={list.data?.pageSize} onPage={setPage}
      toolbar={<>
        <input className="input" placeholder="کاربر (نام/موبایل) یا پیج" value={q} onChange={(e) => setQ(e.target.value)} aria-label="جستجو" disabled={status === 'queued'} />
        <select className="select" value={status} onChange={(e) => setStatus(e.target.value)} aria-label="وضعیت">
          <option value="">همهٔ وضعیت‌ها</option><option value="ok">موفق</option><option value="error">ناموفق</option><option value="skipped">ردشده</option><option value="queued">در صف</option>
        </select>
        <input type="date" className="input ltr" value={from} onChange={(e) => setFrom(e.target.value)} aria-label="از تاریخ" disabled={status === 'queued'} />
        <input type="date" className="input ltr" value={to} onChange={(e) => setTo(e.target.value)} aria-label="تا تاریخ" disabled={status === 'queued'} />
      </>} />
  );
}

const QSTATE: [string, string][] = [['pending', 'در انتظار'], ['processing', 'در حال پردازش'], ['failed', 'ناموفق'], ['cancelled', 'لغوشده']];

function QueueGrid({ onChanged }: { onChanged: () => void }) {
  const { toast } = useToast();
  const [state, setState] = useState('failed');
  const [kind, setKind] = useState('');
  const [q, setQ] = useState('');
  const term = useDebounced(q);
  const [page, setPage] = useState(1);
  const [busy, setBusy] = useState<number | 'all' | null>(null);
  useEffect(() => { setPage(1); }, [state, kind, term]);
  const list = useLoad(() => api<QPage>(`/api/admin/queue?state=${state}&kind=${kind}&q=${encodeURIComponent(term)}&page=${page}`), [state, kind, term, page]);
  const c = list.data?.counts;

  async function act(id: number | 'all', path: string, ok: string) {
    setBusy(id);
    try { await api(path, { method: 'POST' }); toast(ok); list.reload(); onChanged(); } catch (e) { toast(errorText(e), 'err'); } finally { setBusy(null); }
  }

  const cols: Col<QRow>[] = [
    { key: 'i', head: 'شناسه', cell: (r) => <span className="ltr">#{r.id}</span> },
    { key: 'k', head: 'نوع رویداد', cell: (r) => KIND[r.kind] ?? r.kind },
    { key: 'p', head: 'پیج', cell: (r) => r.page ? <span className="ltr">@{r.page}</span> : '—' },
    { key: 'c', head: 'ایجاد', cell: (r) => faDateTime(r.createdAt) },
    { key: 'l', head: 'آخرین تلاش', cell: (r) => r.lastAttemptAt ? faDateTime(r.lastAttemptAt) : '—' },
    { key: 'a', head: 'تلاش', cell: (r) => `${faNum(r.attempts)} از ${faNum(list.data?.maxAttempts ?? 5)}` },
    { key: 'e', head: 'علت توقف', cell: (r) => <span className="muted">{r.error ?? (r.attempts > 0 ? 'منتظر تلاش بعدی' : '—')}</span> },
    { key: 'x', head: '', end: true, cell: (r) => (
      <span className="row" style={{ gap: 6 }}>
        {state === 'failed' && <button className="btn btn-sm" disabled={busy === r.id} onClick={() => act(r.id, `/api/admin/queue/${r.id}/retry`, 'برای تلاش مجدد در صف قرار گرفت')}>تلاش مجدد</button>}
        {state === 'pending' && <button className="btn btn-sm btn-ghost" disabled={busy === r.id} onClick={() => act(r.id, `/api/admin/queue/${r.id}/cancel`, 'لغو شد')}>لغو</button>}
      </span>
    ) },
  ];

  return (
    <>
      <DataGrid title="صف پردازش رویدادها" cols={cols} rows={list.data?.items} rowKey={(r) => r.id} loading={list.loading} error={list.error} onRetry={list.reload}
        page={page} total={list.data?.total} pageSize={list.data?.pageSize} onPage={setPage}
        empty={state === 'failed' ? 'مورد ناموفقی نیست.' : 'موردی نیست.'}
        toolbar={<>
          <select className="select" value={state} onChange={(e) => setState(e.target.value)} aria-label="وضعیت صف">
            {QSTATE.map(([v, l]) => <option key={v} value={v}>{l}{c ? ` (${faNum(c[v as keyof typeof c])})` : ''}</option>)}
          </select>
          <select className="select" value={kind} onChange={(e) => setKind(e.target.value)} aria-label="نوع رویداد">
            <option value="">همهٔ انواع</option>{Object.entries(KIND).map(([k, l]) => <option key={k} value={k}>{l}</option>)}
          </select>
          <input className="input" placeholder="شناسه رویداد یا متن خطا" value={q} onChange={(e) => setQ(e.target.value)} aria-label="جستجو" />
          {state === 'failed' && (c?.failed ?? 0) > 0 && <button className="btn btn-sm" disabled={busy === 'all'} onClick={() => act('all', '/api/admin/queue/retry-failed', 'همهٔ موارد ناموفق دوباره در صف قرار گرفتند')}>تلاش مجدد همه (تا ۲۰۰ مورد)</button>}
        </>} />
      <p className="hint">تلاش مجدد باعث ارسال تکراری نمی‌شود: هر رویداد با شناسهٔ یکتای خودش فقط یک‌بار پردازش می‌شود. مورد «در حال پردازش» را نمی‌شود لغو کرد.</p>
    </>
  );
}
