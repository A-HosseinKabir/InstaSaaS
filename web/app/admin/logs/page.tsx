'use client';

import { useEffect, useState } from 'react';
import { api, errorText } from '@/lib/api';
import { faDateTime } from '@/lib/format';
import type { AdminAuditRow, Paged } from '@/lib/types';
import { Pager, AdminHeader, Badge, DataGrid, useDebounced, type Col } from '@/components/admin';
import { ErrorBox, Skeleton, useLoad, useToast } from '@/components/ui';

const LABEL: Record<string, string> = {
  'user.block': 'مسدود کردن کاربر', 'user.unblock': 'رفع مسدودی', 'user.rename': 'تغییر نام کاربر', 'tenant.grant': 'تغییر/اعطای پلن', 'tenant.extend': 'تغییر مدت اشتراک', 'tenant.revoke': 'لغو اشتراک',
  'payment.verify': 'استعلام پرداخت', 'plan.create': 'ساخت پلن', 'plan.update': 'ویرایش پلن', 'plan.delete': 'حذف پلن', 'plan.trial': 'تعیین پلن آزمایشی',
  'coupon.create': 'ساخت کد تخفیف', 'coupon.update': 'ویرایش کد تخفیف', 'coupon.delete': 'حذف کد تخفیف', 'page.disconnect': 'قطع اتصال پیج',
  'system.stop': 'توقف اضطراری ارسال', 'system.resume': 'فعال‌سازی مجدد ارسال', 'settings.update': 'تغییر تنظیمات', 'notification.send': 'ارسال اعلان',
  'payment.activate': 'فعال‌سازی دستی اشتراک پرداخت', 'page.pause': 'توقف پیج', 'page.resume': 'ازسرگیری پیج', 'automation.pause': 'توقف اتوماسیون', 'automation.resume': 'ازسرگیری اتوماسیون',
  'queue.retry': 'تلاش مجدد صف', 'queue.retry_all': 'تلاش مجدد همهٔ صف', 'queue.cancel': 'لغو مورد صف',
  'admin.add': 'افزودن مدیر', 'admin.role': 'تغییر نقش مدیر', 'admin.enable': 'فعال‌سازی مدیر', 'admin.disable': 'غیرفعال‌سازی مدیر', 'admin.remove': 'حذف دسترسی مدیر',
};
const KIND: Record<string, string> = { Send: 'ارسال پیام', Instagram: 'اتصال اینستاگرام', Payment: 'پرداخت', Webhook: 'وب‌هوک', Sms: 'سرویس پیامک', Processing: 'پردازش' };
interface Err { id: number; kind: string; message: string; state: string; createdAt: string; user: string | null; page: string | null }

export default function AdminLogs() {
  const [tab, setTab] = useState<'audit' | 'errors' | 'logins'>('audit');
  return (
    <>
      <AdminHeader title="لاگ‌ها" />
      <div className="seg" role="group" aria-label="نوع لاگ">
        <button aria-pressed={tab === 'audit'} onClick={() => setTab('audit')}>عملیات مدیران</button>
        <button aria-pressed={tab === 'errors'} onClick={() => setTab('errors')}>خطاهای سیستم</button>
        <button aria-pressed={tab === 'logins'} onClick={() => setTab('logins')}>ورودها</button>
      </div>
      {tab === 'audit' ? <Audit /> : tab === 'errors' ? <Errors /> : <Logins />}
    </>
  );
}

function Audit() {
  const [page, setPage] = useState(1);
  const { data, loading, error, reload } = useLoad(() => api<AdminAuditRow[]>(`/api/admin/audit?page=${page}`), [page]);
  if (loading) return <Skeleton h={60} n={5} />;
  if (error || !data) return <ErrorBox text={error ?? 'خطا'} onRetry={reload} />;
  return (
    <>
      <ul className="list">
        {data.map((a) => (
          <li key={a.id} className="card stack">
            <div><b>{LABEL[a.action] ?? a.action}</b> <span className="ltr">{a.target}</span></div>
            {a.detail && <div className="muted small">{a.detail}</div>}
            {(a.oldValue || a.newValue) && (
              <div className="admin-cols">
                <div className="admin-diff"><span className="muted">مقدار قبلی: </span>{a.oldValue ?? '—'}</div>
                <div className="admin-diff"><span className="muted">مقدار جدید: </span>{a.newValue ?? '—'}</div>
              </div>
            )}
            <div className="muted small">{a.admin} · {faDateTime(a.createdAt)}</div>
          </li>
        ))}
      </ul>
      {data.length === 0 && <p className="muted">هنوز موردی ثبت نشده.</p>}
      <Pager page={page} total={data.length < 30 ? page * 30 : page * 30 + 1} pageSize={30} onPage={setPage} />
    </>
  );
}

function Errors() {
  const { toast } = useToast();
  const [kind, setKind] = useState('');
  const [state, setState] = useState('New');
  const [page, setPage] = useState(1);
  useEffect(() => { setPage(1); }, [kind, state]);
  const { data, loading, error, reload } = useLoad(() => api<Paged<Err>>(`/api/admin/errors?kind=${kind}&state=${state}&page=${page}`), [kind, state, page]);
  async function mark(id: number) { try { await api(`/api/admin/errors/${id}/reviewed`, { method: 'POST' }); reload(); } catch (e) { toast(errorText(e), 'err'); } }
  async function markAll() { try { await api('/api/admin/errors/review-all', { method: 'POST' }); toast('همه بررسی‌شده شد'); reload(); } catch (e) { toast(errorText(e), 'err'); } }
  return (
    <>
      <div className="row" style={{ gap: 8, flexWrap: 'wrap' }}>
        <select className="select" style={{ maxWidth: 200 }} value={kind} onChange={(e) => setKind(e.target.value)} aria-label="نوع خطا">
          <option value="">همهٔ انواع</option>{Object.entries(KIND).map(([k, l]) => <option key={k} value={k}>{l}</option>)}
        </select>
        <select className="select" style={{ maxWidth: 180 }} value={state} onChange={(e) => setState(e.target.value)} aria-label="وضعیت بررسی">
          <option value="New">بررسی‌نشده</option><option value="Reviewed">بررسی‌شده</option><option value="">همه</option>
        </select>
        <button className="btn btn-sm btn-ghost" onClick={markAll}>همه را بررسی‌شده کن</button>
      </div>
      {loading ? <Skeleton h={70} n={4} /> : error || !data ? <ErrorBox text={error ?? 'خطا'} onRetry={reload} /> : (
        <>
          <ul className="list">
            {data.items.map((e) => (
              <li key={e.id} className="card stack">
                <div className="row" style={{ justifyContent: 'space-between' }}>
                  <span className="badge badge-warn">{KIND[e.kind] ?? e.kind}</span>
                  <span className="muted small">{faDateTime(e.createdAt)}</span>
                </div>
                <div className="admin-diff ltr">{e.message}</div>
                <div className="row" style={{ justifyContent: 'space-between' }}>
                  <span className="muted small">{e.user ? <span className="ltr">{e.user}</span> : ''} {e.page ? <span className="ltr">@{e.page}</span> : ''}</span>
                  {e.state === 'New' ? <button className="btn btn-sm" onClick={() => mark(e.id)}>بررسی شد</button> : <span className="badge badge-ok">بررسی‌شده</span>}
                </div>
              </li>
            ))}
          </ul>
          {data.items.length === 0 && <p className="muted">خطایی نیست 🎉</p>}
          <Pager page={page} total={data.total} pageSize={data.pageSize} onPage={setPage} />
        </>
      )}
    </>
  );
}

interface Login { id: number; phone: string; userId: string | null; success: boolean; reason: string | null; ip: string | null; userAgent: string | null; createdAt: string }

function Logins() {
  const [q, setQ] = useState('');
  const term = useDebounced(q);
  const [result, setResult] = useState('');
  const [staff, setStaff] = useState(false);
  const [page, setPage] = useState(1);
  useEffect(() => { setPage(1); }, [term, result, staff]);
  const { data, loading, error, reload } = useLoad(() => api<Paged<Login>>(`/api/admin/logins?q=${encodeURIComponent(term)}&result=${result}&staffOnly=${staff}&page=${page}`), [term, result, staff, page]);
  const cols: Col<Login>[] = [
    { key: 't', head: 'زمان', cell: (l) => faDateTime(l.createdAt) },
    { key: 'p', head: 'موبایل', cell: (l) => l.userId ? <a className="ltr" href={`/admin/users/${l.userId}`}>{l.phone}</a> : <span className="ltr">{l.phone}</span> },
    { key: 's', head: 'نتیجه', cell: (l) => <Badge tone={l.success ? 'ok' : 'err'}>{l.success ? 'موفق' : 'ناموفق'}</Badge> },
    { key: 'r', head: 'علت', cell: (l) => <span className="muted">{l.reason ?? '—'}</span> },
    { key: 'i', head: 'آی‌پی', cell: (l) => <span className="ltr muted">{l.ip ?? '—'}</span> },
    { key: 'd', head: 'دستگاه', cell: (l) => <span className="muted small ltr">{(l.userAgent ?? '').slice(0, 60) || '—'}</span> },
  ];
  return (
    <DataGrid title="تاریخچهٔ ورود (کد تأیید)" cols={cols} rows={data?.items} rowKey={(l) => l.id} loading={loading} error={error} onRetry={reload}
      page={page} total={data?.total} pageSize={data?.pageSize} onPage={setPage}
      toolbar={<>
        <input className="input" placeholder="موبایل یا آی‌پی" value={q} onChange={(e) => setQ(e.target.value)} aria-label="جستجو" />
        <select className="select" value={result} onChange={(e) => setResult(e.target.value)} aria-label="نتیجه"><option value="">همهٔ ورودها</option><option value="ok">موفق</option><option value="fail">ناموفق</option></select>
        <label className="row" style={{ gap: 6 }}><input type="checkbox" checked={staff} onChange={(e) => setStaff(e.target.checked)} /> فقط مدیران</label>
      </>} />
  );
}
