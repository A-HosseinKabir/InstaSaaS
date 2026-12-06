'use client';

import Link from 'next/link';
import { useParams } from 'next/navigation';
import { useState } from 'react';
import { api, errorText } from '@/lib/api';
import { faDate, faDateTime, faNum } from '@/lib/format';
import { AdminHeader, Badge, KV, PAGE_STATUS } from '@/components/admin';
import { ConfirmSheet, ErrorBox, Skeleton, useLoad, useToast } from '@/components/ui';

interface Auto { id: string; trigger: string; keywords: string; matchAll: boolean; isActive: boolean; adminPaused: boolean }
interface Detail { paused: boolean; automationList: Auto[]; id: string; username: string; instagramUserId: string; createdAt: string; expiresAt: string | null; active: boolean; status: string; owner: { ownerId: string; phone: string; name: string | null } | null;
  lastSuccess: string | null; lastError: { errorMessage: string | null; createdAt: string } | null; automations: number; activeAutomations: number; messagesSent: number; recentErrors: { errorMessage: string | null; createdAt: string }[] }

export default function AdminPagePage() {
  const { id } = useParams<{ id: string }>();
  const { toast } = useToast();
  const me = useLoad(() => api<{ isSuperAdmin: boolean }>('/api/admin/me'));
  const { data: d, loading, error, reload } = useLoad(() => api<Detail>(`/api/admin/pages/${id}`), [id]);
  const [confirm, setConfirm] = useState(false);
  const [busy, setBusy] = useState(false);
  const [pauseOpen, setPauseOpen] = useState(false);

  async function pause(url: string, paused: boolean, ok: string) {
    setBusy(true);
    try { await api(url, { method: 'POST', body: { paused } }); toast(ok); setPauseOpen(false); reload(); }
    catch (e) { toast(errorText(e), 'err'); } finally { setBusy(false); }
  }

  if (loading) return <><AdminHeader title="پیج" crumbs={[['پیج‌ها', '/admin/pages']]} /><Skeleton h={120} n={2} /></>;
  if (error || !d) return <ErrorBox text={error ?? 'خطا'} onRetry={reload} />;
  const tone = PAGE_STATUS[d.status]?.[1] === 'badge-ok' ? 'ok' : PAGE_STATUS[d.status]?.[1] === 'badge-err' ? 'err' : 'warn';

  return (
    <>
      <AdminHeader title={`@${d.username}`} crumbs={[['پیج‌ها', '/admin/pages'], [`@${d.username}`]]}
        action={me.data?.isSuperAdmin && (
          <span className="row" style={{ gap: 8 }}>
            {d.paused
              ? <button className="btn btn-primary" disabled={busy} onClick={() => pause(`/api/admin/pages/${id}/pause`, false, 'پاسخ‌های خودکار این پیج دوباره فعال شد')}>ازسرگیری پاسخ‌ها</button>
              : <button className="btn btn-ghost" onClick={() => setPauseOpen(true)}>توقف پاسخ‌های این پیج</button>}
            {d.active && <button className="btn btn-ghost" onClick={() => setConfirm(true)}>قطع اتصال پیج</button>}
          </span>
        )} />
      {d.paused && <p className="card" style={{ borderColor: 'var(--coral)' }}>پاسخ‌های خودکار این پیج توسط مدیر متوقف شده است. پیام‌های ورودی ذخیره می‌شوند ولی پاسخی ارسال نمی‌شود.</p>}
      <div className="profile">
        <aside className="profile-side">
          <section className="card">
            <KV rows={[
              ['وضعیت', <Badge key="s" tone={tone}>{PAGE_STATUS[d.status]?.[0] ?? d.status}</Badge>],
              ['شناسه اینستاگرام', <span key="i" className="ltr">{d.instagramUserId}</span>],
              ['مالک', d.owner ? <Link key="o" href={`/admin/users/${d.owner.ownerId}`}>{d.owner.name ?? d.owner.phone}</Link> : '—'],
              ['تاریخ اتصال', faDate(d.createdAt)],
              ['اعتبار ورود تا', d.expiresAt ? faDate(d.expiresAt) : '—'],
              ['آخرین ارتباط موفق', d.lastSuccess ? faDateTime(d.lastSuccess) : '—'],
            ]} />
          </section>
        </aside>
        <div className="profile-main">
          <div className="admin-tiles">
            {([['اتوماسیون', faNum(d.automations)], ['اتوماسیون فعال', faNum(d.activeAutomations)], ['پیام پردازش‌شده', faNum(d.messagesSent)]] as [string, string][]).map(([l, v]) => (
              <div key={l} className="card"><div className="muted small">{l}</div><div className="admin-n">{v}</div></div>
            ))}
          </div>
          <section className="gridcard">
            <div className="gridcard-head"><h3>اتوماسیون‌ها</h3></div>
            <div className="grid-scroll"><table className="grid"><thead><tr><th>نوع</th><th>کلمات</th><th>وضعیت</th><th></th></tr></thead><tbody>
              {d.automationList.map((a) => (
                <tr key={a.id}><td>{a.trigger === 'Dm' ? 'دایرکت' : 'کامنت'}</td><td>{a.matchAll ? 'هر پیام' : a.keywords}</td>
                  <td>{a.adminPaused ? <Badge tone="err">متوقف توسط مدیر</Badge> : a.isActive ? <Badge tone="ok">فعال</Badge> : <Badge tone="">غیرفعال</Badge>}</td>
                  <td style={{ textAlign: 'end' }}>{me.data?.isSuperAdmin && <button className="btn btn-sm btn-ghost" disabled={busy} onClick={() => pause(`/api/admin/automations/${a.id}/pause`, !a.adminPaused, a.adminPaused ? 'اتوماسیون ازسرگرفته شد' : 'اتوماسیون متوقف شد')}>{a.adminPaused ? 'ازسرگیری' : 'توقف'}</button>}</td></tr>
              ))}
              {d.automationList.length === 0 && <tr><td colSpan={4} className="grid-empty">اتوماسیونی ندارد.</td></tr>}
            </tbody></table></div>
          </section>
          <section className="gridcard">
            <div className="gridcard-head"><h3>آخرین خطاها</h3></div>
            <div className="grid-scroll"><table className="grid"><thead><tr><th>زمان</th><th>خطا</th></tr></thead><tbody>
              {d.recentErrors.map((e, i) => <tr key={i}><td>{faDateTime(e.createdAt)}</td><td>{e.errorMessage ?? '—'}</td></tr>)}
              {d.recentErrors.length === 0 && <tr><td colSpan={2} className="grid-empty">خطایی ثبت نشده.</td></tr>}
            </tbody></table></div>
          </section>
        </div>
      </div>
      <ConfirmSheet open={pauseOpen} onClose={() => setPauseOpen(false)} busy={busy} danger title="پاسخ‌های خودکار این پیج متوقف شود؟"
        text="پیام‌های ورودی ذخیره می‌شوند ولی هیچ پاسخ و پیگیری خودکاری از این پیج ارسال نمی‌شود، تا وقتی دوباره فعالش کنی. صاحب پیج خودش نمی‌تواند این توقف را بردارد." confirmLabel="متوقف کن"
        onConfirm={() => pause(`/api/admin/pages/${id}/pause`, true, 'پاسخ‌های این پیج متوقف شد')} />
      <ConfirmSheet open={confirm} onClose={() => setConfirm(false)} busy={busy} danger title="اتصال این پیج قطع شود؟"
        text="پاسخ‌های خودکار این پیج متوقف می‌شود. کاربر می‌تواند از داخل برنامه دوباره آن را وصل کند." confirmLabel="قطع کن"
        onConfirm={async () => { setBusy(true); try { await api(`/api/admin/pages/${id}/disconnect`, { method: 'POST' }); toast('اتصال قطع شد'); setConfirm(false); reload(); } catch (e) { toast(errorText(e), 'err'); } finally { setBusy(false); } }} />
    </>
  );
}
