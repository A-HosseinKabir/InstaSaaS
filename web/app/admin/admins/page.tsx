'use client';

import { AdminHeader } from '@/components/admin';
import { useState } from 'react';
import { api, errorText } from '@/lib/api';
import { faDate } from '@/lib/format';
import { ConfirmSheet, ErrorBox, Skeleton, useLoad, useToast } from '@/components/ui';

interface Row { userId: string; phone: string; name: string | null; role: 'SuperAdmin' | 'Support'; active: boolean; fromConfig: boolean; createdAt: string }
const ROLE: Record<string, string> = { SuperAdmin: 'مدیر کل (دسترسی کامل)', Support: 'پشتیبان (کاربران، اشتراک‌ها، پیج‌ها و تیکت‌ها؛ فقط مشاهده، جز پاسخ به تیکت)' };

export default function AdminAdmins() {
  const { toast } = useToast();
  const { data, loading, error, reload } = useLoad(() => api<Row[]>('/api/admin/admins'));
  const [phone, setPhone] = useState('');
  const [role, setRole] = useState<'Support' | 'SuperAdmin'>('Support');
  const [busy, setBusy] = useState(false);
  const [remove, setRemove] = useState<Row | null>(null);

  async function run(fn: () => Promise<unknown>, ok: string) {
    setBusy(true);
    try { await fn(); toast(ok); reload(); } catch (e) { toast(errorText(e), 'err'); } finally { setBusy(false); }
  }

  return (
    <>
      <AdminHeader title="مدیران" sub="کسی که اضافه می‌کنی باید قبلاً یک‌بار با همان شماره وارد برنامه شده باشد." />
      <section className="card stack">
        <div className="field"><label htmlFor="ap">موبایل</label><input id="ap" className="input ltr" inputMode="tel" value={phone} onChange={(e) => setPhone(e.target.value)} placeholder="09123456789" /></div>
        <div className="field"><label htmlFor="ar">نقش</label>
          <select id="ar" className="select" value={role} onChange={(e) => setRole(e.target.value as typeof role)}>{Object.entries(ROLE).map(([k, l]) => <option key={k} value={k}>{l}</option>)}</select></div>
        <button className="btn btn-primary" disabled={busy || !phone.trim()} onClick={() => run(async () => { await api('/api/admin/admins', { method: 'POST', body: { phone, role } }); setPhone(''); }, 'مدیر اضافه شد')}>افزودن مدیر</button>
      </section>
      {loading ? <Skeleton h={70} n={3} /> : error || !data ? <ErrorBox text={error ?? 'خطا'} onRetry={reload} /> : (
        <ul className="list">
          {data.map((a) => (
            <li key={a.userId} className="card stack">
              <div className="row" style={{ justifyContent: 'space-between' }}>
                <b className="ltr">{a.phone}</b>
                <span className="row" style={{ gap: 6 }}>
                  <span className="badge badge-brand">{a.role === 'SuperAdmin' ? 'مدیر کل' : 'پشتیبان'}</span>
                  {!a.active && <span className="badge badge-err">غیرفعال</span>}
                  {a.fromConfig && <span className="badge">تنظیمات سرور</span>}
                </span>
              </div>
              <div className="muted small">{a.name ?? ''} · از {faDate(a.createdAt)}</div>
              {!a.fromConfig && (
                <div className="row" style={{ gap: 8, flexWrap: 'wrap' }}>
                  <select className="select" style={{ maxWidth: 150 }} value={a.role} aria-label="نقش" disabled={busy}
                    onChange={(e) => run(() => api(`/api/admin/admins/${a.userId}/role`, { method: 'PUT', body: { role: e.target.value } }), 'نقش تغییر کرد')}>
                    <option value="Support">پشتیبان</option><option value="SuperAdmin">مدیر کل</option>
                  </select>
                  <button className="btn btn-sm btn-ghost" disabled={busy} onClick={() => run(() => api(`/api/admin/admins/${a.userId}/active`, { method: 'POST', body: { active: !a.active } }), a.active ? 'مدیر غیرفعال شد' : 'مدیر فعال شد')}>{a.active ? 'غیرفعال کردن' : 'فعال کردن'}</button>
                  <button className="btn btn-sm btn-ghost" onClick={() => setRemove(a)}>حذف دسترسی</button>
                </div>
              )}
            </li>
          ))}
        </ul>
      )}
      <ConfirmSheet open={!!remove} onClose={() => setRemove(null)} busy={busy} danger title="دسترسی این مدیر حذف شود؟" text="دیگر وارد پنل مدیریت نمی‌شود. حساب عادی او در برنامه سر جایش می‌ماند." confirmLabel="حذف کن"
        onConfirm={() => run(async () => { await api(`/api/admin/admins/${remove!.userId}`, { method: 'DELETE' }); setRemove(null); }, 'دسترسی حذف شد')} />
    </>
  );
}
