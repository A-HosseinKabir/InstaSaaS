'use client';

import { useState } from 'react';
import { api, errorText } from '@/lib/api';
import { useAccount } from '@/lib/account';
import { useAuth } from '@/lib/auth';
import { PERM_OPTIONS, permTitle, type PermKey } from '@/lib/perms';
import type { PageAccessRow } from '@/lib/types';
import PageBar from '@/components/PageBar';
import { IconEdit, IconPlus, IconTrash } from '@/components/icons';
import { ConfirmSheet, Empty, ErrorBox, Notice, PageHeader, Sheet, Skeleton, useLoad, useToast } from '@/components/ui';

export default function AccessPage() {
  const { selected, loading: accLoading } = useAccount();
  const { isOwner } = useAuth();
  const { toast } = useToast();
  const accId = selected?.id;
  const { data, loading, error, reload } = useLoad(
    () => (accId && isOwner ? api<PageAccessRow[]>(`/api/accounts/${accId}/access`) : Promise.resolve([] as PageAccessRow[])), [accId, isOwner]);

  const [form, setForm] = useState<{ id: string | null } | null>(null);
  const [name, setName] = useState('');
  const [phone, setPhone] = useState('');
  const [perms, setPerms] = useState<PermKey[]>([]);
  const [err, setErr] = useState('');
  const [busy, setBusy] = useState(false);
  const [remove, setRemove] = useState<PageAccessRow | null>(null);

  function openNew() { setForm({ id: null }); setName(''); setPhone(''); setPerms([]); setErr(''); }
  function openEdit(r: PageAccessRow) { setForm({ id: r.id }); setName(r.name); setPhone(r.phone); setPerms(r.perms as PermKey[]); setErr(''); }
  const toggle = (k: PermKey) => setPerms((p) => (p.includes(k) ? p.filter((x) => x !== k) : [...p, k]));

  async function save() {
    if (!form || !accId) return;
    if (!name.trim()) return setErr('نام ادمین را بنویس.');
    if (form.id === null && !phone.trim()) return setErr('شمارهٔ موبایل را بنویس.');
    if (perms.length === 0) return setErr('حداقل یک دسترسی را انتخاب کن.');
    setBusy(true); setErr('');
    try {
      if (form.id === null) await api(`/api/accounts/${accId}/access`, { method: 'POST', body: { name: name.trim(), phone: phone.trim(), perms } });
      else await api(`/api/accounts/${accId}/access/${form.id}`, { method: 'PUT', body: { name: name.trim(), perms } });
      setForm(null); reload();
      toast(form.id === null ? 'دسترسی ثبت شد و برایش پیامک رفت' : 'دسترسی تغییر کرد');
    } catch (e) { setErr(errorText(e)); }
    finally { setBusy(false); }
  }

  async function del() {
    if (!remove || !accId) return;
    setBusy(true);
    try { await api(`/api/accounts/${accId}/access/${remove.id}`, { method: 'DELETE' }); setRemove(null); reload(); toast('دسترسی حذف شد'); }
    catch (e) { toast(errorText(e), 'err'); }
    finally { setBusy(false); }
  }

  return (
    <>
      <PageBar />
      <PageHeader title="دسترسی ادمین" sub={selected ? `کسانی که به @${selected.username} دسترسی دارند.` : undefined} back="/dashboard"
        action={isOwner && selected ? <button className="btn btn-primary btn-sm" onClick={openNew}><IconPlus style={{ width: 18, height: 18 }} /> افزودن</button> : undefined} />

      {accLoading || loading ? <Skeleton h={92} n={3} /> :
        !isOwner ? <Empty title="فقط مالک" text="دسترسی ادمین را فقط مالک حساب می‌تواند مدیریت کند." /> :
        !selected ? <Empty title="پیجی وصل نیست" text="اول یک پیج وصل کن." /> :
        error || !data ? <ErrorBox text={error ?? 'خطا'} onRetry={reload} /> : (
          <>
            <Notice kind="info">این افراد با شمارهٔ موبایل خودشان وارد می‌شوند و بدون رمز اینستاگرام، فقط همین پیج و بخش‌هایی را که تعیین کرده‌ای می‌بینند.</Notice>
            {data.length === 0 ? <Empty title="هنوز کسی اضافه نشده" text="با «افزودن» به یک نفر دسترسی بده." /> : (
              <ul className="list">
                {data.map((r) => (
                  <li key={r.id} className="card stack">
                    <div className="item">
                      <span className="grow"><b>{r.name}</b><span className="muted ltr" style={{ display: 'block' }}>{r.phone}</span></span>
                      {!r.joined && <span className="badge badge-warn">منتظر پذیرش دعوت</span>}
                    </div>
                    <div className="inbox-labels">{r.perms.map((k) => <span key={k} className="badge badge-brand">{permTitle(k)}</span>)}</div>
                    <div className="row-2">
                      <button className="btn btn-ghost" onClick={() => openEdit(r)}><IconEdit style={{ width: 18, height: 18 }} /> ویرایش</button>
                      <button className="btn btn-ghost" onClick={() => setRemove(r)}><IconTrash style={{ width: 18, height: 18 }} /> حذف</button>
                    </div>
                  </li>
                ))}
              </ul>
            )}
          </>
        )}

      <Sheet open={!!form} onClose={() => setForm(null)} title={form?.id ? 'ویرایش دسترسی' : 'افزودن ادمین'}
        footer={<button className="btn btn-primary btn-block" disabled={busy} onClick={() => void save()}>{busy ? 'کمی صبر کن…' : 'ذخیره'}</button>}>
        <div className="field">
          <label htmlFor="an">نام ادمین</label>
          <input id="an" className="input" value={name} maxLength={60} onChange={(e) => setName(e.target.value)} />
        </div>
        <div className="field">
          <label htmlFor="ap">شمارهٔ موبایل ادمین</label>
          <input id="ap" className="input ltr" inputMode="tel" placeholder="09123456789" value={phone} disabled={!!form?.id} onChange={(e) => setPhone(e.target.value)} />
          {form?.id && <p className="hint">شماره قابل تغییر نیست؛ برای شمارهٔ دیگر، این را حذف و دوباره اضافه کن.</p>}
        </div>
        <div className="field">
          <span className="label">تنظیمات دسترسی</span>
          <div className="lbl-list" role="group" aria-label="دسترسی‌ها">
            {PERM_OPTIONS.map((o) => (
              <button key={o.key} type="button" className="lbl-opt" role="checkbox" aria-checked={perms.includes(o.key)} onClick={() => toggle(o.key)}>
                <span className="grow"><b>{o.title}</b><span className="muted small" style={{ display: 'block' }}>{o.hint}</span></span><span className="cbx" />
              </button>
            ))}
          </div>
        </div>
        {err && <p className="field-err" role="alert">{err}</p>}
        {!form?.id && <p className="muted small">برایش پیامک دعوت می‌رود. بعد از ورود با همین شماره، باید دعوت را در «تنظیمات ← تیم» قبول کند.</p>}
      </Sheet>

      <ConfirmSheet open={!!remove} onClose={() => setRemove(null)} busy={busy} danger title="این دسترسی حذف شود؟"
        text="دسترسی او به این پیج فوراً قطع می‌شود." confirmLabel="حذف" onConfirm={() => void del()} />
    </>
  );
}
