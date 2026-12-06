'use client';

import { AdminHeader } from '@/components/admin';
import { useEffect, useState } from 'react';
import { api, errorText } from '@/lib/api';
import { faDateTime } from '@/lib/format';
import { ErrorBox, Skeleton, Switch, useLoad, useToast } from '@/components/ui';

interface S { siteName: string; supportPhone: string; supportEmail: string; registrationOpen: boolean; trialEnabled: boolean; trialDays: number; maintenanceOn: boolean; maintenanceText: string; smsEnabled: boolean; paymentsEnabled: boolean }
interface Resp {
  settings: S;
  sms: { provider: string; configured: boolean; devConsole: boolean; otpTemplateId: number; lastError: { message: string; createdAt: string } | null };
  payment: { gateway: string; merchant: string; sandbox: boolean; baseUrl: string; configured: boolean; lastError: { message: string; createdAt: string } | null };
}

export default function AdminSettings() {
  const { toast } = useToast();
  const { data, loading, error, reload } = useLoad(() => api<Resp>('/api/admin/settings'));
  const [f, setF] = useState<S | null>(null);
  const [busy, setBusy] = useState(false);
  useEffect(() => { if (data) setF({ ...data.settings, supportPhone: data.settings.supportPhone ?? '', supportEmail: data.settings.supportEmail ?? '', maintenanceText: data.settings.maintenanceText ?? '' }); }, [data]);
  const set = <K extends keyof S>(k: K, v: S[K]) => setF((x) => (x ? { ...x, [k]: v } : x));

  async function save() {
    if (!f) return;
    setBusy(true);
    try { await api('/api/admin/settings', { method: 'PUT', body: f }); toast('تنظیمات ذخیره شد'); reload(); } catch (e) { toast(errorText(e), 'err'); } finally { setBusy(false); }
  }

  if (loading) return <Skeleton h={120} n={3} />;
  if (error || !data || !f) return <ErrorBox text={error ?? 'خطا'} onRetry={reload} />;
  const Row = ({ label, v, on, hint }: { label: string; v: boolean; on: (b: boolean) => void; hint?: string }) => (
    <div><div className="row" style={{ justifyContent: 'space-between' }}><span>{label}</span><Switch checked={v} onChange={on} label={label} /></div>{hint && <p className="hint">{hint}</p>}</div>
  );
  return (
    <>
      <AdminHeader title="تنظیمات سیستم" action={<button className="btn btn-primary btn-sm" disabled={busy} onClick={save}>{busy ? 'در حال ذخیره…' : 'ذخیره'}</button>} />
      <section className="card stack">
        <h3>عمومی</h3>
        <div className="field"><label htmlFor="sn">نام سیستم</label><input id="sn" className="input" value={f.siteName} onChange={(e) => set('siteName', e.target.value)} /></div>
        <div className="row-2">
          <div className="field"><label htmlFor="sp">شمارهٔ پشتیبانی</label><input id="sp" className="input ltr" value={f.supportPhone} onChange={(e) => set('supportPhone', e.target.value)} /></div>
          <div className="field"><label htmlFor="se">ایمیل پشتیبانی</label><input id="se" className="input ltr" value={f.supportEmail} onChange={(e) => set('supportEmail', e.target.value)} /></div>
        </div>
      </section>
      <section className="card stack">
        <h3>ثبت‌نام و دورهٔ آزمایشی</h3>
        <Row label="ثبت‌نام کاربر جدید باز است" v={f.registrationOpen} on={(b) => set('registrationOpen', b)} hint="با خاموش‌کردن، فقط کاربران فعلی می‌توانند وارد شوند." />
        <Row label="دورهٔ آزمایشی (Trial) فعال است" v={f.trialEnabled} on={(b) => set('trialEnabled', b)} hint="اگر خاموش باشد، کاربر جدید بدون اشتراک شروع می‌کند. روی کاربران قبلی اثری ندارد." />
        <div className="field"><label htmlFor="td">مدت Trial (روز)</label><input id="td" className="input ltr" inputMode="numeric" value={f.trialDays} onChange={(e) => set('trialDays', Number(e.target.value.replace(/\D/g, '') || 0))} disabled={!f.trialEnabled} /></div>
      </section>
      <section className="card stack">
        <h3>حالت تعمیر (Maintenance)</h3>
        <Row label="حالت تعمیر روشن است" v={f.maintenanceOn} on={(b) => set('maintenanceOn', b)} hint="کاربران پیام زیر را می‌بینند. وب‌هوک‌ها، ورود و پنل مدیریت کار می‌کنند و پیام‌ها همچنان ذخیره می‌شوند." />
        <div className="field"><label htmlFor="mt">متن نمایش‌داده‌شده</label><textarea id="mt" className="textarea" rows={3} value={f.maintenanceText} onChange={(e) => set('maintenanceText', e.target.value)} /></div>
      </section>
      <section className="card stack">
        <h3>پیامک</h3>
        <Row label="ارسال پیامک ورود فعال است" v={f.smsEnabled} on={(b) => set('smsEnabled', b)} hint="با خاموش‌کردن، کد ورود ارسال نمی‌شود و هیچ‌کس نمی‌تواند وارد شود." />
        <p className="muted small">
          سرویس: {data.sms.provider} · {data.sms.devConsole ? 'حالت توسعه (کنسول)' : data.sms.configured ? 'کلید API تنظیم شده' : 'کلید API تنظیم نشده'} · قالب ورود: {data.sms.otpTemplateId || '—'}<br />
          آخرین خطا: {data.sms.lastError ? `${faDateTime(data.sms.lastError.createdAt)} — ${data.sms.lastError.message}` : 'ندارد'}
        </p>
        <p className="hint">کلید و قالب پیامک در تنظیمات سرور (appsettings / متغیرهای محیطی) است، نه اینجا.</p>
      </section>
      <section className="card stack">
        <h3>پرداخت</h3>
        <Row label="پرداخت آنلاین فعال است" v={f.paymentsEnabled} on={(b) => set('paymentsEnabled', b)} hint="با خاموش‌کردن، خرید و تمدید برای کاربران متوقف می‌شود (فعال‌سازی دستی توسط مدیر کار می‌کند)." />
        <p className="muted small">
          درگاه فعال: {data.payment.gateway} · {data.payment.configured ? (data.payment.sandbox ? 'حالت آزمایشی (sandbox)' : 'حالت واقعی') : 'merchant تنظیم نشده'} · merchant: <span className="ltr">{data.payment.merchant || '—'}</span><br />
          آدرس: <span className="ltr">{data.payment.baseUrl}</span><br />
          آخرین خطای درگاه: {data.payment.lastError ? `${faDateTime(data.payment.lastError.createdAt)} — ${data.payment.lastError.message}` : 'ندارد'}
        </p>
        <p className="hint">کد merchant در تنظیمات سرور است و برای امنیت از اینجا تغییر نمی‌کند.</p>
      </section>
    </>
  );
}
