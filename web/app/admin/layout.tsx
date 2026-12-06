'use client';

import Link from 'next/link';
import { usePathname, useRouter } from 'next/navigation';
import { useEffect, useState } from 'react';
import { api } from '@/lib/api';
import { useAuth } from '@/lib/auth';
import { faDateTime } from '@/lib/format';
import { Spinner } from '@/components/ui';

interface Me { isSuperAdmin: boolean; isStaff: boolean; role: string | null }
// role: S = super admin only, A = any staff (super admin or support)
const I = {
  home: 'M3 11l9-8 9 8M5 10v10h5v-6h4v6h5V10',
  pulse: 'M3 12h4l3-8 4 16 3-8h4',
  users: 'M16 19v-1a4 4 0 00-4-4H7a4 4 0 00-4 4v1M9.5 10a3.5 3.5 0 100-7 3.5 3.5 0 000 7M21 19v-1a4 4 0 00-3-3.9M16 3.2a3.5 3.5 0 010 6.6',
  repeat: 'M17 2l4 4-4 4M3 11V9a3 3 0 013-3h15M7 22l-4-4 4-4M21 13v2a3 3 0 01-3 3H3',
  card: 'M3 6h18v12H3zM3 10h18M7 15h3',
  layers: 'M12 3l9 5-9 5-9-5 9-5zM3 13l9 5 9-5',
  tag: 'M3 12V4h8l10 10-8 8L3 12zM7.5 8.5h.01',
  at: 'M16 12a4 4 0 11-8 0 4 4 0 018 0zM16 12v1.5a2.5 2.5 0 005 0V12a9 9 0 10-3.5 7.1',
  msg: 'M21 12a8 8 0 01-11.6 7.1L3 21l1.9-5.6A8 8 0 1121 12z',
  life: 'M12 21a9 9 0 100-18 9 9 0 000 18zM12 15a3 3 0 100-6 3 3 0 000 6zM5.6 5.6l3.2 3.2M15.2 15.2l3.2 3.2M18.4 5.6l-3.2 3.2M8.8 15.2l-3.2 3.2',
  bell: 'M18 8a6 6 0 10-12 0c0 7-3 9-3 9h18s-3-2-3-9M13.7 21a2 2 0 01-3.4 0',
  shield: 'M12 3l8 3v6c0 5-3.5 8-8 9-4.5-1-8-4-8-9V6l8-3z',
  file: 'M14 3H6a1 1 0 00-1 1v16a1 1 0 001 1h12a1 1 0 001-1V8l-5-5zM14 3v5h5M9 13h6M9 17h6',
  cog: 'M12 15a3 3 0 100-6 3 3 0 000 6zM19.4 15a1.7 1.7 0 00.3 1.8l.1.1a2 2 0 11-2.8 2.8l-.1-.1a1.7 1.7 0 00-1.8-.3 1.7 1.7 0 00-1 1.5V21a2 2 0 11-4 0v-.1a1.7 1.7 0 00-1.1-1.5 1.7 1.7 0 00-1.8.3l-.1.1a2 2 0 11-2.8-2.8l.1-.1a1.7 1.7 0 00.3-1.8 1.7 1.7 0 00-1.5-1H3a2 2 0 110-4h.1a1.7 1.7 0 001.5-1.1 1.7 1.7 0 00-.3-1.8l-.1-.1a2 2 0 112.8-2.8l.1.1a1.7 1.7 0 001.8.3H9a1.7 1.7 0 001-1.5V3a2 2 0 114 0v.1a1.7 1.7 0 001 1.5 1.7 1.7 0 001.8-.3l.1-.1a2 2 0 112.8 2.8l-.1.1a1.7 1.7 0 00-.3 1.8V9a1.7 1.7 0 001.5 1H21a2 2 0 110 4h-.1a1.7 1.7 0 00-1.5 1z',
};
const GROUPS: { title: string; items: { href: string; label: string; r: 'S' | 'A'; icon: keyof typeof I }[] }[] = [
  { title: '', items: [{ href: '/admin', label: 'نمای کلی', r: 'S', icon: 'home' }] },
  { title: 'کاربران و فروش', items: [
    { href: '/admin/users', label: 'کاربران', r: 'A', icon: 'users' },
    { href: '/admin/subscriptions', label: 'اشتراک‌ها', r: 'A', icon: 'repeat' },
    { href: '/admin/payments', label: 'تراکنش‌ها', r: 'S', icon: 'card' },
    { href: '/admin/plans', label: 'پلن‌ها', r: 'S', icon: 'layers' },
    { href: '/admin/coupons', label: 'کد تخفیف', r: 'S', icon: 'tag' },
  ] },
  { title: 'سیستم', items: [
    { href: '/admin/pages', label: 'پیج‌ها', r: 'A', icon: 'at' },
    { href: '/admin/messages', label: 'پیام‌ها و اتوماسیون', r: 'S', icon: 'msg' },
    { href: '/admin/health', label: 'سلامت سرویس‌ها', r: 'S', icon: 'pulse' },
    { href: '/admin/tickets', label: 'تیکت‌ها', r: 'A', icon: 'life' },
    { href: '/admin/notifications', label: 'اعلان‌ها', r: 'S', icon: 'bell' },
  ] },
  { title: 'مدیریت', items: [
    { href: '/admin/admins', label: 'مدیران', r: 'S', icon: 'shield' },
    { href: '/admin/logs', label: 'لاگ‌ها', r: 'S', icon: 'file' },
    { href: '/admin/settings', label: 'تنظیمات', r: 'S', icon: 'cog' },
  ] },
];
const NAV = GROUPS.flatMap((g) => g.items);

export default function AdminLayout({ children }: { children: React.ReactNode }) {
  const { ready, token } = useAuth();
  const router = useRouter();
  const path = usePathname() ?? '';
  const [me, setMe] = useState<Me | null | false>(null);
  const [stop, setStop] = useState<{ emergencyStop: boolean; stoppedAt: string | null; stoppedBy: string | null } | null>(null);

  useEffect(() => {
    if (!ready) return;
    if (!token) { router.replace('/login'); return; }
    api<Me>('/api/admin/me').then((r) => setMe(r.isStaff ? r : false)).catch(() => setMe(false));
  }, [ready, token, router]);

  useEffect(() => {
    if (me && me.isSuperAdmin) api<typeof stop>('/api/admin/system').then(setStop).catch(() => { /* banner is optional */ });
  }, [me, path]);

  useEffect(() => { if (me && !me.isSuperAdmin && path === '/admin') router.replace('/admin/users'); }, [me, path, router]);

  if (me === null) return <div style={{ minHeight: '100dvh', display: 'grid', placeItems: 'center' }}><Spinner /></div>;
  if (me === false) return (
    <div style={{ minHeight: '100dvh', display: 'grid', placeItems: 'center', padding: 24, textAlign: 'center' }}>
      <div><h2>دسترسی ندارید</h2><p className="muted">این بخش فقط برای مدیران است.</p><Link href="/dashboard" className="btn btn-primary" style={{ marginTop: 12 }}>بازگشت به داشبورد</Link></div>
    </div>
  );
  const needsSuper = NAV.find((n) => n.r === 'S' && (n.href === '/admin' ? path === '/admin' : path.startsWith(n.href)));
  return (
    <div className="admin">
      <aside className="admin-side">
        <div className="admin-brand">
          <span className="admin-logo" aria-hidden="true">پ</span>
          <span><b>پاسخیار</b><small>{me.isSuperAdmin ? 'مدیر کل' : 'پشتیبان'}</small></span>
        </div>
        <nav className="admin-nav" aria-label="بخش‌های مدیریت">
          {GROUPS.map((g) => {
            const its = g.items.filter((n) => n.r === 'A' || me.isSuperAdmin);
            if (its.length === 0) return null;
            return (
              <div key={g.title || 'main'} className="admin-group">
                {g.title && <div className="admin-group-label">{g.title}</div>}
                {its.map((n) => (
                  <Link key={n.href} href={n.href} aria-current={(n.href === '/admin' ? path === '/admin' : path.startsWith(n.href)) ? 'page' : undefined}>
                    <svg viewBox="0 0 24 24" aria-hidden="true"><path d={I[n.icon]} /></svg>{n.label}
                  </Link>
                ))}
              </div>
            );
          })}
        </nav>
        {me.isSuperAdmin && (
          <div className="admin-stopbox">
            <b>توقف اضطراری ارسال</b>
            <span>پاسخ‌های خودکار همهٔ کاربران را متوقف یا دوباره فعال می‌کند.</span>
            <Link href="/admin/messages">باز کردن کنترل</Link>
          </div>
        )}
      </aside>
      <div className="admin-body">
        <header className="admin-bar">
          <span className={`admin-pill ${stop?.emergencyStop ? 'bad' : ''}`}>{stop?.emergencyStop ? 'ارسال خودکار متوقف است' : 'سیستم در حال کار است'}</span>
          <span style={{ flex: 1 }} />
          <Link href="/dashboard" className="btn btn-ghost btn-sm">بازگشت به برنامه</Link>
        </header>
        {stop?.emergencyStop && (
          <div className="admin-alert" role="alert">
            ارسال خودکار سراسری متوقف است{stop.stoppedAt ? ` (از ${faDateTime(stop.stoppedAt)}${stop.stoppedBy ? ` توسط ${stop.stoppedBy}` : ''})` : ''}. <Link href="/admin/messages">از اینجا فعالش کن</Link>
          </div>
        )}
        <main className="admin-main">
          {needsSuper && !me.isSuperAdmin ? <p className="muted">این بخش فقط برای مدیر کل است. یکی از بخش‌های منوی کناری را انتخاب کن.</p> : children}
        </main>
      </div>
    </div>
  );
}
