'use client';

import { AdminHeader } from '@/components/admin';
import { useState } from 'react';
import { api, errorText } from '@/lib/api';
import { faNum } from '@/lib/format';
import type { AdminPlan } from '@/lib/types';
import { ConfirmSheet, ErrorBox, Sheet, Skeleton, Switch, useLoad, useToast } from '@/components/ui';

type Form = {
  id?: string; name: string; description: string; priceToman: string; durationDays: string; maxInstagramAccounts: string; maxAutomations: string; maxTeamMembers: string;
  unlimitedReplies: boolean; maxRepliesPerMonth: string; features: string[]; discountPercent: string; discountEndsAt: string;
  isActive: boolean; isPublic: boolean; sortOrder: string;
};
const num = (s: string) => Number(s.replace(/\D/g, '') || 0);
const digits = (s: string) => s.replace(/[^\d]/g, '');
const blank = (allFeatures: string[]): Form => ({
  name: '', description: '', priceToman: '', durationDays: '30', maxInstagramAccounts: '1', maxAutomations: '5', maxTeamMembers: '3', unlimitedReplies: false, maxRepliesPerMonth: '1000',
  features: allFeatures, discountPercent: '0', discountEndsAt: '', isActive: true, isPublic: true, sortOrder: '0',
});
const fromPlan = (p: AdminPlan): Form => ({
  id: p.id, name: p.name, description: p.description ?? '', priceToman: String(p.priceToman), durationDays: String(p.durationDays),
  maxInstagramAccounts: String(p.maxInstagramAccounts), maxAutomations: String(p.maxAutomations), maxTeamMembers: String(p.maxTeamMembers),
  unlimitedReplies: p.maxRepliesPerMonth == null, maxRepliesPerMonth: String(p.maxRepliesPerMonth ?? 1000), features: p.features,
  discountPercent: String(p.discountPercent), discountEndsAt: p.discountEndsAt ? p.discountEndsAt.slice(0, 10) : '', isActive: p.isActive, isPublic: p.isPublic, sortOrder: String(p.sortOrder),
});

export default function AdminPlans() {
  const { toast } = useToast();
  const { data, loading, error, reload } = useLoad(() => api<{ plans: AdminPlan[]; features: { key: string; title: string }[] }>('/api/admin/plans'));
  const [f, setF] = useState<Form | null>(null);
  const [del, setDel] = useState<AdminPlan | null>(null);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');

  async function save() {
    if (!f) return;
    setBusy(true); setErr('');
    const body = {
      name: f.name, description: f.description || null, priceToman: num(f.priceToman), durationDays: num(f.durationDays),
      maxInstagramAccounts: num(f.maxInstagramAccounts), maxAutomations: num(f.maxAutomations), maxTeamMembers: num(f.maxTeamMembers),
      maxRepliesPerMonth: f.unlimitedReplies ? null : num(f.maxRepliesPerMonth), features: f.features,
      discountPercent: num(f.discountPercent), discountEndsAt: f.discountEndsAt ? new Date(f.discountEndsAt + 'T23:59:59').toISOString() : null,
      isActive: f.isActive, isPublic: f.isPublic, sortOrder: num(f.sortOrder),
    };
    try {
      if (f.id) await api(`/api/admin/plans/${f.id}`, { method: 'PUT', body }); else await api('/api/admin/plans', { method: 'POST', body });
      toast('پلن ذخیره شد'); setF(null); reload();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }

  const set = <K extends keyof Form>(k: K, v: Form[K]) => setF((x) => (x ? { ...x, [k]: v } : x));
  const all = data?.features.map((x) => x.key) ?? [];

  return (
    <>
      <AdminHeader title="پلن‌های فروش" action={data && <button className="btn btn-primary btn-sm" onClick={() => { setF(blank(all)); setErr(''); }}>پلن جدید</button>} />
      {loading ? <Skeleton h={120} n={3} /> : error || !data ? <ErrorBox text={error ?? 'خطا'} onRetry={reload} /> : (
        <ul className="list">
          {data.plans.map((p) => (
            <li key={p.id} className="card stack">
              <div className="row" style={{ justifyContent: 'space-between', flexWrap: 'wrap', gap: 6 }}>
                <h3>{p.name}</h3>
                <span className="row" style={{ gap: 6, flexWrap: 'wrap' }}>
                  {p.isTrialPlan && <span className="badge badge-brand">پلن دورهٔ آزمایشی</span>}
                  {!p.isActive && <span className="badge badge-err">غیرفعال</span>}
                  {!p.isPublic && <span className="badge badge-warn">مخفی</span>}
                </span>
              </div>
              <div>
                {p.finalToman !== p.priceToman && <s className="muted small">{faNum(p.priceToman)} </s>}
                <b>{faNum(p.finalToman)} تومان</b> <span className="muted small">/ {faNum(p.durationDays)} روز</span>
                {p.discountPercent > 0 && <span className="badge badge-ok" style={{ marginInlineStart: 8 }}>{faNum(p.discountPercent)}٪ تخفیف</span>}
              </div>
              <div className="muted small">
                {faNum(p.maxInstagramAccounts)} پیج · {faNum(p.maxAutomations)} اتوماسیون فعال · {faNum(p.maxTeamMembers)} عضو تیم · {p.maxRepliesPerMonth == null ? 'پاسخ نامحدود' : `${faNum(p.maxRepliesPerMonth)} پاسخ در ماه`}<br />
                امکانات: {p.features.length ? data.features.filter((x) => p.features.includes(x.key)).map((x) => x.title).join('، ') : 'هیچ'}<br />
                {faNum(p.tenants)} کاربر · {faNum(p.invoices)} فاکتور
              </div>
              <div className="row" style={{ gap: 8, flexWrap: 'wrap' }}>
                <button className="btn btn-sm" onClick={() => { setF(fromPlan(p)); setErr(''); }}>ویرایش</button>
                {!p.isTrialPlan && <button className="btn btn-ghost btn-sm" onClick={async () => { try { await api(`/api/admin/plans/${p.id}/trial`, { method: 'POST' }); toast('این پلن برای دورهٔ آزمایشی تنظیم شد'); reload(); } catch (e) { toast(errorText(e), 'err'); } }}>استفاده برای دورهٔ آزمایشی</button>}
                <button className="btn btn-ghost btn-sm" onClick={() => setDel(p)}>حذف</button>
              </div>
            </li>
          ))}
        </ul>
      )}

      <Sheet open={!!f} onClose={() => setF(null)} title={f?.id ? 'ویرایش پلن' : 'پلن جدید'}
        footer={<button className="btn btn-primary btn-block" disabled={busy} onClick={save}>{busy ? 'در حال ذخیره…' : 'ذخیره'}</button>}>
        {f && (
          <div className="stack">
            <div className="field"><label htmlFor="pn">نام پلن</label><input id="pn" className="input" value={f.name} onChange={(e) => set('name', e.target.value)} /></div>
            <div className="field"><label htmlFor="pd">توضیح کوتاه (اختیاری)</label><input id="pd" className="input" value={f.description} onChange={(e) => set('description', e.target.value)} /></div>
            <div className="row-2">
              <div className="field"><label htmlFor="pp">قیمت (تومان)</label><input id="pp" className="input ltr" inputMode="numeric" value={f.priceToman} onChange={(e) => set('priceToman', digits(e.target.value))} /><p className="hint">۰ = رایگان</p></div>
              <div className="field"><label htmlFor="pdu">مدت (روز)</label><input id="pdu" className="input ltr" inputMode="numeric" value={f.durationDays} onChange={(e) => set('durationDays', digits(e.target.value))} /></div>
            </div>
            <div className="row-2">
              <div className="field"><label htmlFor="pa">تعداد پیج مجاز</label><input id="pa" className="input ltr" inputMode="numeric" value={f.maxInstagramAccounts} onChange={(e) => set('maxInstagramAccounts', digits(e.target.value))} /></div>
              <div className="field"><label htmlFor="pau">اتوماسیون فعال هم‌زمان</label><input id="pau" className="input ltr" inputMode="numeric" value={f.maxAutomations} onChange={(e) => set('maxAutomations', digits(e.target.value))} /></div>
            </div>
            <div className="field"><label htmlFor="ptm">تعداد اعضای تیم</label><input id="ptm" className="input ltr" inputMode="numeric" value={f.maxTeamMembers} onChange={(e) => set('maxTeamMembers', digits(e.target.value))} /><p className="hint">اعضا و دعوت‌های باز؛ دسترسی‌های پیج جدا حساب می‌شود.</p></div>
            <div className="field">
              <div className="row" style={{ justifyContent: 'space-between' }}><span className="label">پاسخ هوشمند نامحدود</span><Switch checked={f.unlimitedReplies} onChange={(v) => set('unlimitedReplies', v)} label="پاسخ نامحدود" /></div>
              {!f.unlimitedReplies && <><label htmlFor="pr">تعداد پاسخ هوشمند در ماه</label><input id="pr" className="input ltr" inputMode="numeric" value={f.maxRepliesPerMonth} onChange={(e) => set('maxRepliesPerMonth', digits(e.target.value))} /><p className="hint">هر پیام یا کامنتی که خودکار پاسخ داده شود یک پاسخ حساب می‌شود. شمارش از اول هر ماه میلادی دوباره شروع می‌شود.</p></>}
            </div>
            <div className="field">
              <span className="label">امکانات این پلن</span>
              {data!.features.map((ft) => (
                <div key={ft.key} className="row" style={{ justifyContent: 'space-between', padding: '6px 0' }}>
                  <span>{ft.title}</span>
                  <Switch label={ft.title} checked={f.features.includes(ft.key)} onChange={(v) => set('features', v ? [...f.features, ft.key] : f.features.filter((x) => x !== ft.key))} />
                </div>
              ))}
            </div>
            <div className="row-2">
              <div className="field"><label htmlFor="pdp">تخفیف پلن (٪)</label><input id="pdp" className="input ltr" inputMode="numeric" value={f.discountPercent} onChange={(e) => set('discountPercent', digits(e.target.value))} /></div>
              <div className="field"><label htmlFor="pde">پایان تخفیف</label><input id="pde" type="date" className="input ltr" value={f.discountEndsAt} onChange={(e) => set('discountEndsAt', e.target.value)} disabled={num(f.discountPercent) === 0} /><p className="hint">خالی = بدون پایان</p></div>
            </div>
            <div className="row" style={{ justifyContent: 'space-between' }}><span>فعال (قابل خرید)</span><Switch checked={f.isActive} onChange={(v) => set('isActive', v)} label="فعال" /></div>
            <div className="row" style={{ justifyContent: 'space-between' }}><span>نمایش در صفحهٔ پلن‌ها</span><Switch checked={f.isPublic} onChange={(v) => set('isPublic', v)} label="نمایش عمومی" /></div>
            <div className="field"><label htmlFor="ps">ترتیب نمایش</label><input id="ps" className="input ltr" inputMode="numeric" value={f.sortOrder} onChange={(e) => set('sortOrder', digits(e.target.value))} /></div>
            {err && <p className="field-err" role="alert">{err}</p>}
          </div>
        )}
      </Sheet>

      <ConfirmSheet open={!!del} onClose={() => setDel(null)} busy={busy} danger title={`پلن «${del?.name}» حذف شود؟`}
        text="اگر کاربر یا فاکتوری به این پلن وصل باشد حذف نمی‌شود؛ در این حالت آن را غیرفعال کن." confirmLabel="حذف"
        onConfirm={async () => { setBusy(true); try { await api(`/api/admin/plans/${del!.id}`, { method: 'DELETE' }); toast('پلن حذف شد'); setDel(null); reload(); } catch (e) { toast(errorText(e), 'err'); setDel(null); } finally { setBusy(false); } }} />
    </>
  );
}
