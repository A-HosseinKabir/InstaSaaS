'use client';

import { useState } from 'react';
import { api, errorText } from '@/lib/api';
import { faDate, faDateTime, faNum } from '@/lib/format';
import type { AdminCoupon, AdminPlan } from '@/lib/types';
import { AdminHeader, Badge, DataGrid, type Col } from '@/components/admin';
import { Sheet, Switch, useLoad, useToast } from '@/components/ui';

type Form = { id?: string; code: string; kind: 'percent' | 'amount'; value: string; maxUses: string; perTenant: string; minAmount: string; expiresAt: string; planId: string; isActive: boolean };
interface Use { id: string; createdAt: string; amountToman: number; discountToman: number; phone: string | null }
const digits = (s: string) => s.replace(/[^\d]/g, '');
const blank: Form = { code: '', kind: 'percent', value: '10', maxUses: '', perTenant: '', minAmount: '', expiresAt: '', planId: '', isActive: true };

export default function AdminCoupons() {
  const { toast } = useToast();
  const { data, loading, error, reload } = useLoad(async () => {
    const [coupons, p] = await Promise.all([api<AdminCoupon[]>('/api/admin/coupons'), api<{ plans: AdminPlan[] }>('/api/admin/plans')]);
    return { coupons, plans: p.plans };
  });
  const [f, setF] = useState<Form | null>(null);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState('');
  const [uses, setUses] = useState<{ code: string; rows: Use[] } | null>(null);
  const set = <K extends keyof Form>(k: K, v: Form[K]) => setF((x) => (x ? { ...x, [k]: v } : x));

  async function save() {
    if (!f) return;
    setBusy(true); setErr('');
    const v = Number(f.value || 0);
    const body = {
      code: f.code, percent: f.kind === 'percent' ? v : 0, amountToman: f.kind === 'amount' ? v : 0,
      maxUses: f.maxUses ? Number(f.maxUses) : null, maxUsesPerTenant: f.perTenant ? Number(f.perTenant) : null, minAmountToman: f.minAmount ? Number(f.minAmount) : 0,
      expiresAt: f.expiresAt ? new Date(f.expiresAt + 'T23:59:59').toISOString() : null, planId: f.planId || null, isActive: f.isActive,
    };
    try {
      if (f.id) await api(`/api/admin/coupons/${f.id}`, { method: 'PUT', body }); else await api('/api/admin/coupons', { method: 'POST', body });
      toast('ذخیره شد'); setF(null); reload();
    } catch (e) { setErr(errorText(e)); } finally { setBusy(false); }
  }

  async function remove(c: AdminCoupon) {
    try { await api(`/api/admin/coupons/${c.id}`, { method: 'DELETE' }); toast('حذف شد'); reload(); } catch (e) { toast(errorText(e), 'err'); }
  }
  async function showUses(c: AdminCoupon) {
    try { setUses({ code: c.code, rows: await api<Use[]>(`/api/admin/coupons/${c.id}/uses`) }); } catch (e) { toast(errorText(e), 'err'); }
  }
  function edit(c: AdminCoupon) {
    setErr('');
    setF({ id: c.id, code: c.code, kind: c.percent > 0 ? 'percent' : 'amount', value: String(c.percent > 0 ? c.percent : c.amountToman), maxUses: c.maxUses ? String(c.maxUses) : '',
      perTenant: c.maxUsesPerTenant ? String(c.maxUsesPerTenant) : '', minAmount: c.minAmountToman ? String(c.minAmountToman) : '', expiresAt: c.expiresAt ? c.expiresAt.slice(0, 10) : '', planId: c.planId ?? '', isActive: c.isActive });
  }

  const cols: Col<AdminCoupon>[] = [
    { key: 'c', head: 'کد', cell: (c) => <b className="ltr">{c.code}</b> },
    { key: 'd', head: 'تخفیف', cell: (c) => c.percent > 0 ? `${faNum(c.percent)}٪` : `${faNum(c.amountToman)} تومان` },
    { key: 'u', head: 'استفاده', cell: (c) => `${faNum(c.usedCount)}${c.maxUses ? ` از ${faNum(c.maxUses)}` : ''}` },
    { key: 'r', head: 'محدودیت‌ها', cell: (c) => <span className="muted small">
      {[c.maxUsesPerTenant ? `هر مشتری ${faNum(c.maxUsesPerTenant)} بار` : '', c.minAmountToman ? `حداقل خرید ${faNum(c.minAmountToman)} ت` : '', c.planId ? `فقط «${data?.plans.find((p) => p.id === c.planId)?.name ?? '؟'}»` : 'همهٔ پلن‌ها'].filter(Boolean).join(' · ')}</span> },
    { key: 'e', head: 'انقضا', cell: (c) => c.expiresAt ? faDate(c.expiresAt) : '—' },
    { key: 's', head: 'وضعیت', cell: (c) => <Badge tone={c.isActive ? 'ok' : 'err'}>{c.isActive ? 'فعال' : 'غیرفعال'}</Badge> },
    { key: 'x', head: '', end: true, cell: (c) => (
      <span className="row" style={{ gap: 6 }}>
        <button className="btn btn-sm" onClick={() => showUses(c)}>تاریخچه</button>
        <button className="btn btn-sm" onClick={() => edit(c)}>ویرایش</button>
        <button className="btn btn-sm btn-ghost" onClick={() => remove(c)}>حذف</button>
      </span>
    ) },
  ];

  return (
    <>
      <AdminHeader title="کد تخفیف" sub="کد موقع خرید وارد می‌شود و روی قیمت (بعد از تخفیف خود پلن) اعمال می‌شود. کدی که استفاده شده حذف نمی‌شود؛ غیرفعالش کن."
        action={<button className="btn btn-primary" onClick={() => { setF(blank); setErr(''); }}>کد جدید</button>} />
      <DataGrid title="کدهای تخفیف" cols={cols} rows={data?.coupons} rowKey={(c) => c.id} loading={loading} error={error} onRetry={reload} empty="هنوز کدی نساخته‌ای." />
      <Sheet open={!!f} onClose={() => setF(null)} title={f?.id ? 'ویرایش کد' : 'کد تخفیف جدید'}
        footer={<button className="btn btn-primary btn-block" disabled={busy} onClick={save}>{busy ? 'در حال ذخیره…' : 'ذخیره'}</button>}>
        {f && (
          <div className="stack">
            <div className="field"><label htmlFor="cc">کد (انگلیسی)</label><input id="cc" className="input ltr" value={f.code} onChange={(e) => set('code', e.target.value.toUpperCase())} placeholder="NOROUZ" /></div>
            <div className="seg" role="group" aria-label="نوع تخفیف">
              <button aria-pressed={f.kind === 'percent'} onClick={() => set('kind', 'percent')}>درصدی</button>
              <button aria-pressed={f.kind === 'amount'} onClick={() => set('kind', 'amount')}>مبلغ ثابت</button>
            </div>
            <div className="field"><label htmlFor="cv">{f.kind === 'percent' ? 'درصد تخفیف' : 'مبلغ تخفیف (تومان)'}</label><input id="cv" className="input ltr" inputMode="numeric" value={f.value} onChange={(e) => set('value', digits(e.target.value))} /></div>
            <div className="row-2">
              <div className="field"><label htmlFor="cm">سقف کل استفاده</label><input id="cm" className="input ltr" inputMode="numeric" value={f.maxUses} onChange={(e) => set('maxUses', digits(e.target.value))} placeholder="نامحدود" /></div>
              <div className="field"><label htmlFor="cpt">سقف برای هر مشتری</label><input id="cpt" className="input ltr" inputMode="numeric" value={f.perTenant} onChange={(e) => set('perTenant', digits(e.target.value))} placeholder="نامحدود" /></div>
            </div>
            <div className="row-2">
              <div className="field"><label htmlFor="cmin">حداقل مبلغ خرید (تومان)</label><input id="cmin" className="input ltr" inputMode="numeric" value={f.minAmount} onChange={(e) => set('minAmount', digits(e.target.value))} placeholder="بدون حداقل" /></div>
              <div className="field"><label htmlFor="ce">تاریخ انقضا</label><input id="ce" type="date" className="input ltr" value={f.expiresAt} onChange={(e) => set('expiresAt', e.target.value)} /></div>
            </div>
            <div className="field"><label htmlFor="cp">محدود به پلن</label>
              <select id="cp" className="select" value={f.planId} onChange={(e) => set('planId', e.target.value)}>
                <option value="">همهٔ پلن‌ها</option>{data?.plans.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
              </select></div>
            <div className="row" style={{ justifyContent: 'space-between' }}><span>فعال</span><Switch checked={f.isActive} onChange={(v) => set('isActive', v)} label="فعال" /></div>
            {err && <p className="field-err" role="alert">{err}</p>}
          </div>
        )}
      </Sheet>
      <Sheet open={!!uses} onClose={() => setUses(null)} title={`تاریخچهٔ استفاده از ${uses?.code ?? ''}`}>
        {uses && (uses.rows.length === 0 ? <p className="muted">هنوز پرداخت موفقی با این کد ثبت نشده.</p> : (
          <ul className="list">{uses.rows.map((u) => (
            <li key={u.id} className="card"><b>{faNum(u.amountToman)} تومان</b> <span className="muted small">(تخفیف {faNum(u.discountToman)})</span>
              <div className="muted small"><span className="ltr">{u.phone ?? '—'}</span> · {faDateTime(u.createdAt)}</div></li>
          ))}</ul>
        ))}
      </Sheet>
    </>
  );
}
