'use client';

import { useEffect, useState } from 'react';
import { api, errorText } from '@/lib/api';
import { IconInbox } from './icons';
import { useToast } from './ui';

type State = 'loading' | 'unsupported' | 'off-server' | 'denied' | 'off' | 'on' | 'error';

const b64ToBytes = (b64: string) => {
  const pad = '='.repeat((4 - (b64.length % 4)) % 4);
  const raw = atob((b64 + pad).replace(/-/g, '+').replace(/_/g, '/'));
  return Uint8Array.from(raw, (c) => c.charCodeAt(0));
};

// "Notify me about new direct messages" switch (Web Push). Needs the service worker from /sw.js.
// On iPhone it only works after "Add to Home Screen" (iOS 16.4+).
export default function PushToggle() {
  const { toast } = useToast();
  const [state, setState] = useState<State>('loading');
  const [busy, setBusy] = useState(false);

  // The app registers /sw.js only in production builds; here we register it ourselves so this also works in `next dev`.
  async function registration() {
    return (await navigator.serviceWorker.getRegistration('/')) ?? (await navigator.serviceWorker.register('/sw.js', { scope: '/' }));
  }
  async function ready(): Promise<ServiceWorkerRegistration> {
    const reg = await registration();
    if (reg.active) return reg;
    return await Promise.race([
      navigator.serviceWorker.ready,
      new Promise<never>((_, rej) => setTimeout(() => rej(new Error('service worker not ready')), 8000)),
    ]);
  }

  useEffect(() => {
    (async () => {
      if (!('serviceWorker' in navigator) || !('PushManager' in window) || !('Notification' in window)) return setState('unsupported');
      try {
        const k = await api<{ enabled: boolean }>('/api/push/key');
        if (!k.enabled) return setState('off-server');
        if (Notification.permission === 'denied') return setState('denied');
        const reg = await ready();
        setState((await reg.pushManager.getSubscription()) ? 'on' : 'off');
      } catch { setState('error'); }
    })();
  }, []); // eslint-disable-line react-hooks/exhaustive-deps

  async function enable() {
    setBusy(true);
    try {
      const perm = await Notification.requestPermission();
      if (perm !== 'granted') { setState(perm === 'denied' ? 'denied' : 'off'); return; }
      const { publicKey } = await api<{ publicKey: string }>('/api/push/key');
      const reg = await ready();
      const sub = (await reg.pushManager.getSubscription())
        ?? await reg.pushManager.subscribe({ userVisibleOnly: true, applicationServerKey: b64ToBytes(publicKey) });
      const j = sub.toJSON();
      await api('/api/push/subscribe', { method: 'POST', body: { endpoint: j.endpoint, keys: { p256dh: j.keys?.p256dh, auth: j.keys?.auth } } });
      setState('on');
      toast('اعلان دایرکت جدید روشن شد');
    } catch (e) { toast(errorText(e), 'err'); }
    finally { setBusy(false); }
  }

  async function disable() {
    setBusy(true);
    try {
      const reg = await ready();
      const sub = await reg.pushManager.getSubscription();
      if (sub) {
        await api('/api/push/unsubscribe', { method: 'POST', body: { endpoint: sub.endpoint } }).catch(() => undefined);
        await sub.unsubscribe();
      }
      setState('off');
      toast('اعلان خاموش شد');
    } catch (e) { toast(errorText(e), 'err'); }
    finally { setBusy(false); }
  }

  async function test() {
    setBusy(true);
    try {
      const r = await api<{ devices: number; results: { host: string; ok: boolean; error: string | null }[] }>('/api/push/test', { method: 'POST' });
      if (r.devices === 0) toast('دستگاهی ثبت نشده؛ اول «روشن کن» را بزن', 'err');
      else if (r.results.every((x) => x.ok)) toast('اعلان آزمایشی ارسال شد؛ تا چند ثانیه دیگر می‌رسد');
      else toast(r.results.find((x) => !x.ok)?.error ?? 'ارسال ناموفق بود', 'err');
    } catch (e) { toast(errorText(e), 'err'); }
    finally { setBusy(false); }
  }

  const note: Partial<Record<State, string>> = {
    unsupported: 'این مرورگر اعلان را پشتیبانی نمی‌کند. در آیفون اول برنامه را با «افزودن به صفحهٔ اصلی» نصب کن.',
    'off-server': 'اعلان‌ها هنوز روی سرور فعال نشده‌اند.',
    denied: 'اعلان برای این سایت مسدود شده؛ از تنظیمات مرورگر اجازه‌اش را بده.',
    error: 'راه‌اندازی اعلان ناموفق بود. صفحه را دوباره باز کن؛ اگر ادامه داشت، مرورگر باید HTTPS یا localhost باشد.',
    loading: 'در حال بررسی…',
  };

  return (
    <section className="card stack" aria-label="اعلان دایرکت">
      <div className="item">
        <span className="item-ico"><IconInbox /></span>
        <span className="grow"><b>اعلان دایرکت جدید</b><span className="muted small" style={{ display: 'block' }}>وقتی پیام تازه می‌آید، روی همین دستگاه خبرت می‌کنیم.</span></span>
        {(state === 'off' || state === 'on') && (
          <button className={`btn btn-sm ${state === 'on' ? '' : 'btn-primary'}`} disabled={busy} onClick={() => void (state === 'on' ? disable() : enable())}>
            {busy ? '…' : state === 'on' ? 'خاموش کن' : 'روشن کن'}
          </button>
        )}
      </div>
      {state === 'on' && <button className="btn btn-ghost btn-sm" disabled={busy} onClick={() => void test()}>ارسال اعلان آزمایشی</button>}
      {note[state] && <p className="muted small">{note[state]}</p>}
    </section>
  );
}
