'use client';

import Link from 'next/link';
import { api } from '@/lib/api';
import { faNum } from '@/lib/format';
import type { AdminStats } from '@/lib/types';
import { Bars, AdminHeader } from '@/components/admin';
import { ErrorBox, Skeleton, useLoad } from '@/components/ui';

const tm = (n: number) => `${faNum(n)} تومان`;

export default function AdminHome() {
  const { data: s, loading, error, reload } = useLoad(() => api<AdminStats>('/api/admin/stats'));
  if (loading) return <Skeleton h={90} n={4} />;
  if (error || !s) return <ErrorBox text={error ?? 'خطا'} onRetry={reload} />;
  const tiles: [string, string][] = [
    ['درآمد ماه جاری', tm(s.revenueMonthToman)], ['کل کاربران', faNum(s.users)],
    ['کاربران فعال (اشتراک پولی)', faNum(s.tenantsPaidActive)], ['کاربران جدید امروز', faNum(s.newUsersToday)],
    ['اشتراک‌های منقضی', faNum(s.tenantsExpired)], ['پیج‌های متصل', faNum(s.pages)],
    ['اتوماسیون‌های فعال', faNum(s.activeAutomations)], ['پیام‌های ارسال‌شده امروز', faNum(s.messagesToday)],
  ];
  const alerts: [string, number, string, 'hot' | 'warn' | ''][] = [
    ['تیکت باز', s.alerts.openTickets, '/admin/tickets', 'warn'],
    ['پرداخت ناموفق (۳۰ روز)', s.alerts.failedPayments30d, '/admin/payments', 'hot'],
    ['پیج قطع‌شده یا دارای مشکل', s.alerts.disconnectedPages, '/admin/pages', 'hot'],
    ['ارسال ناموفق امروز', s.alerts.failedSendsToday, '/admin/messages', ''],
    ['خطای بررسی‌نشده', s.alerts.newErrors, '/admin/logs', ''],
  ];
  return (
    <>
      <AdminHeader title="نمای کلی" />
      <div className="admin-tiles">
        {tiles.map(([l, v]) => <div key={l} className="card"><div className="muted small">{l}</div><div className="admin-n">{v}</div></div>)}
      </div>
      <div className="admin-cols">
        <section className="card"><h3 style={{ marginBottom: 12 }}>درآمد ۳۰ روز اخیر · {tm(s.revenue30dToman)}</h3><Bars label="درآمد روزانه" unit="تومان" data={s.revenueByDay.map((d) => ({ day: d.day, v: d.toman }))} /></section>
        <section className="card"><h3 style={{ marginBottom: 12 }}>ثبت‌نام کاربران ۳۰ روز اخیر</h3><Bars label="ثبت‌نام روزانه" unit="نفر" data={s.signupsByDay.map((d) => ({ day: d.day, v: d.count }))} /></section>
      </div>
      <section className="card">
        <h3 style={{ marginBottom: 6 }}>نیاز به توجه</h3>
        <div className="admin-attn">
          {alerts.map(([l, n, href, tone]) => (
            <Link key={l} href={href}><b className={n > 0 ? tone : ''}>{faNum(n)}</b><span>{l}</span></Link>
          ))}
        </div>
      </section>
    </>
  );
}
