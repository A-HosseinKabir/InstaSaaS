'use client';

import Link from 'next/link';
import { useParams } from 'next/navigation';
import { useEffect, useState } from 'react';
import { api, errorText } from '@/lib/api';
import { faDate, faDateTime, faNum } from '@/lib/format';
import type { AdminPlan, AdminTenant, AdminUserDetail } from '@/lib/types';
import { AdminHeader, Avatar, Badge, HISTORY_ACTION, KV, PAGE_STATUS, SUB_STATUS, Tabs } from '@/components/admin';
import { ErrorBox, Sheet, Skeleton, useLoad, useToast } from '@/components/ui';

const INV: Record<string, [string, 'ok' | 'warn' | 'err']> = { Paid: ['موفق', 'ok'], Pending: ['در انتظار', 'warn'], Failed: ['ناموفق', 'err'] };

function Usage({ label, used, max }: { label: string; used: number; max: number | null }) {
  const pct = max ? Math.min(100, Math.round((used / max) * 100)) : 0;
  return (
    <div className="usage-row">
      <div><span>{label}</span><b>{faNum(used)}{max == null ? ' (نامحدود)' : ` از ${faNum(max)}`}</b></div>
      <div className={`meter ${pct >= 90 ? 'hot' : ''}`}><span style={{ width: max == null ? '8%' : `${pct}%` }} /></div>
    </div>
  );
}

export default function AdminUserPage() {
  const { id } = useParams<{ id: string }>();
  const { toast } = useToast();
  const me = useLoad(() => api<{ isSuperAdmin: boolean }>('/api/admin/me'));
  const isSuper = !!me.data?.isSuperAdmin;
  const { data, loading, error, reload } = useLoad(async () => {
    const u = await api<AdminUserDetail>(`/api/admin/users/${id}`);
    const plans = isSuper ? (await api<{ plans: AdminPlan[] }>('/api/admin/plans')).plans : [];
    return { u, plans };
  }, [id, isSuper]);
  const [tab, setTab] = useState('overview');
  const [busy, setBusy] = useState(false);
  const [planId, setPlanId] = useState('');
  const [days, setDays] = useState('');
  const [extra, setExtra] = useState('');
  const [name, setName] = useState('');
  const [reason, setReason] = useState('');
  const [ask, setAsk] = useState<'block' | 'revoke' | null>(null);
  const [why, setWhy] = useState('');
  useEffect(() => { setName(data?.u.name ?? ''); }, [data?.u.id, data?.u.name]);

  async function run(fn: () => Promise<unknown>, ok: string) {
    setBusy(true);
    try { await fn(); toast(ok); reload(); } catch (e) { toast(errorText(e), 'err'); } finally { setBusy(false); }
  }

  if (loading) return <><AdminHeader title="کاربر" crumbs={[['کاربران', '/admin/users']]} /><Skeleton h={120} n={3} /></>;
  if (error || !data) return <ErrorBox text={error ?? 'خطا'} onRetry={reload} />;
  const u = data.u;
  const own: AdminTenant | undefined = u.tenants.find((t) => t.isOwner) ?? u.tenants[0];
  const accounts = u.tenants.flatMap((t) => t.accounts);

  return (
    <>
      <AdminHeader title={u.name ?? u.phone} crumbs={[['کاربران', '/admin/users'], [u.name ?? u.phone]]}
        action={isSuper && <button className={`btn ${u.isBlocked ? 'btn-primary' : 'btn-ghost'}`} disabled={busy} onClick={() => u.isBlocked ? run(() => api(`/api/admin/users/${u.id}/block`, { method: 'POST', body: { blocked: false } }), 'حساب دوباره فعال شد') : (setWhy(''), setAsk('block'))}>{u.isBlocked ? 'رفع مسدودی' : 'مسدود کردن حساب'}</button>} />

      <div className="profile">
        <aside className="profile-side">
          <section className="card">
            <div className="profile-hero">
              <Avatar name={u.name ?? u.phone} size={72} />
              <b style={{ fontSize: 17 }}>{u.name ?? 'بدون نام'}</b>
              <span className="ltr muted">{u.phone}</span>
              {u.isBlocked ? <Badge tone="err">مسدود</Badge> : <Badge tone="ok">فعال</Badge>}
            </div>
            <KV rows={[
              ...(u.isBlocked && u.blockReason ? [['علت مسدودی', u.blockReason] as [string, React.ReactNode]] : []),
              ['شناسه', <span key="i" className="ltr" style={{ fontSize: 12 }}>{u.id}</span>],
              ['تاریخ عضویت', faDate(u.createdAt)],
              ['آخرین فعالیت', u.lastActiveAt ? faDateTime(u.lastActiveAt) : '—'],
              ['پلن فعلی', own?.plan ?? 'بدون پلن'],
              ['وضعیت اشتراک', own ? <Badge key="s" tone={own.status === 'Active' ? 'ok' : own.status === 'Trial' ? 'brand' : 'warn'}>{SUB_STATUS[own.status] ?? own.status}</Badge> : '—'],
              ['انقضا', own?.expireDate ? faDate(own.expireDate) : '—'],
            ]} />
          </section>
          {isSuper && (
            <section className="card stack">
              <h3>نام کاربر</h3>
              <input className="input" placeholder="نام" value={name} onChange={(e) => setName(e.target.value)} aria-label="نام" />
              <button className="btn" disabled={busy || name === (u.name ?? '')} onClick={() => run(() => api(`/api/admin/users/${u.id}/name`, { method: 'PUT', body: { name } }), 'نام ذخیره شد')}>ذخیره</button>
            </section>
          )}
        </aside>

        <div className="profile-main">
          <Tabs value={tab} onChange={setTab} tabs={[['overview', 'نمای کلی'], ['subscription', 'اشتراک'], ['pages', `پیج‌ها (${faNum(accounts.length)})`], ['payments', `پرداخت‌ها (${faNum(u.invoices?.length ?? 0)})`]]} />

          {tab === 'overview' && (
            u.tenants.length === 0 ? <p className="muted">این کاربر حساب کاری ندارد.</p> : u.tenants.map((t) => (
              <section key={t.tenantId} className="card stack">
                <div className="row" style={{ justifyContent: 'space-between' }}>
                  <h3>{t.isOwner ? 'حساب خودش' : `عضو حساب دیگری (${t.role})`}{t.name ? <span className="muted small"> · {t.name}</span> : null}</h3>
                  <Badge tone="brand">{t.plan ?? 'بدون پلن'}</Badge>
                </div>
                <div className="usage">
                  <Usage label="پیج متصل" used={t.usage.accounts} max={t.limits.maxAccounts} />
                  <Usage label="اتوماسیون فعال" used={t.usage.activeAutomations} max={t.limits.maxActiveAutomations} />
                  <Usage label="اعضای تیم" used={t.usage.teamMembers} max={t.limits.maxTeamMembers} />
                  <Usage label="پاسخ هوشمند این دوره" used={t.usage.repliesThisMonth} max={t.limits.maxRepliesPerMonth} />
                </div>
              </section>
            ))
          )}

          {tab === 'overview' && (
            <section className="gridcard">
              <div className="gridcard-head"><h3>آخرین ورودها</h3></div>
              <div className="grid-scroll"><table className="grid"><thead><tr><th>زمان</th><th>نتیجه</th><th>علت</th><th>آی‌پی</th></tr></thead><tbody>
                {(u.logins ?? []).map((l) => <tr key={l.id}><td>{faDateTime(l.createdAt)}</td><td><Badge tone={l.success ? 'ok' : 'err'}>{l.success ? 'موفق' : 'ناموفق'}</Badge></td><td className="muted">{l.reason ?? '—'}</td><td className="ltr muted">{l.ip ?? '—'}</td></tr>)}
                {(u.logins ?? []).length === 0 && <tr><td colSpan={4} className="grid-empty">ورودی ثبت نشده.</td></tr>}
              </tbody></table></div>
            </section>
          )}

          {tab === 'subscription' && u.tenants.map((t) => (
            <div key={t.tenantId} className="profile-main">
              <section className="card">
                <h3 style={{ marginBottom: 6 }}>وضعیت اشتراک</h3>
                <KV rows={[['پلن', t.plan ?? 'بدون پلن'], ['وضعیت', SUB_STATUS[t.status] ?? t.status], ['تاریخ شروع', t.startedAt ? faDate(t.startedAt) : '—'], ['تاریخ انقضا', t.expireDate ? faDate(t.expireDate) : '—']]} />
              </section>
              {isSuper && t.isOwner && (
                <section className="card stack">
                  <h3>عملیات اشتراک</h3>
                  <div className="field">
                    <label htmlFor="rs">علت (برای تغییر پلن و مدت الزامی است)</label>
                    <input id="rs" className="input" maxLength={200} placeholder="مثلاً: جبران قطعی سرویس / هدیه پشتیبانی" value={reason} onChange={(e) => setReason(e.target.value)} />
                  </div>
                  <div className="admin-cols">
                    <div className="field">
                      <label>تغییر یا اعطای پلن</label>
                      <select className="select" value={planId} onChange={(e) => setPlanId(e.target.value)}>
                        <option value="">انتخاب پلن…</option>{data.plans.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
                      </select>
                      <input className="input" inputMode="numeric" placeholder="تعداد روز (خالی = مدت پیش‌فرض پلن)" value={days} onChange={(e) => setDays(e.target.value.replace(/\D/g, ''))} />
                      <button className="btn btn-primary" disabled={busy || !planId || reason.trim().length < 3} onClick={() => run(() => api(`/api/admin/tenants/${t.tenantId}/grant`, { method: 'POST', body: { planId, days: days ? Number(days) : null, reason } }), 'پلن فعال شد')}>اعمال پلن</button>
                    </div>
                    <div className="field">
                      <label>افزودن یا کسر روز</label>
                      <input className="input ltr" inputMode="numeric" placeholder="مثلاً 30 یا -5" value={extra} onChange={(e) => setExtra(e.target.value.replace(/[^\d-]/g, ''))} />
                      <button className="btn" disabled={busy || !Number(extra) || reason.trim().length < 3} onClick={() => run(() => api(`/api/admin/tenants/${t.tenantId}/extend`, { method: 'POST', body: { days: Number(extra), reason } }), 'اشتراک تغییر کرد')}>اعمال</button>
                      <button className="btn btn-ghost" onClick={() => { setWhy(''); setAsk('revoke'); }}>لغو فوری اشتراک</button>
                    </div>
                  </div>
                </section>
              )}
              <section className="gridcard">
                <div className="gridcard-head"><h3>تاریخچهٔ اشتراک</h3></div>
                <div className="grid-scroll"><table className="grid"><thead><tr><th>تاریخ</th><th>عملیات</th><th>پلن</th><th>مدت</th><th>انقضای جدید</th><th>توضیح / علت</th></tr></thead><tbody>
                  {t.history.map((h) => <tr key={h.id}><td>{faDate(h.createdAt)}</td><td>{HISTORY_ACTION[h.action] ?? h.action}</td><td>{h.planName}</td><td>{h.days ? `${faNum(h.days)} روز` : '—'}</td><td>{faDate(h.expireAfter)}</td><td className="muted small">{h.note ?? '—'}</td></tr>)}
                  {t.history.length === 0 && <tr><td colSpan={6} className="grid-empty">سابقه‌ای نیست.</td></tr>}
                </tbody></table></div>
              </section>
            </div>
          ))}

          {tab === 'pages' && (
            <section className="gridcard">
              <div className="gridcard-head"><h3>پیج‌های متصل</h3></div>
              <div className="grid-scroll"><table className="grid"><thead><tr><th>پیج</th><th>شناسه</th><th>وضعیت</th><th>تاریخ اتصال</th></tr></thead><tbody>
                {accounts.map((a) => (
                  <tr key={a.id}><td><Link href={`/admin/pages/${a.id}`} className="ltr" style={{ fontWeight: 600 }}>@{a.username}</Link></td><td className="ltr">{a.instagramUserId}</td>
                    <td><Badge tone={PAGE_STATUS[a.status]?.[1] === 'badge-ok' ? 'ok' : PAGE_STATUS[a.status]?.[1] === 'badge-err' ? 'err' : 'warn'}>{PAGE_STATUS[a.status]?.[0] ?? a.status}</Badge></td><td>{faDate(a.createdAt)}</td></tr>
                ))}
                {accounts.length === 0 && <tr><td colSpan={4} className="grid-empty">پیجی متصل نیست.</td></tr>}
              </tbody></table></div>
            </section>
          )}

          {tab === 'payments' && (
            <section className="gridcard">
              <div className="gridcard-head"><h3>پرداخت‌ها</h3></div>
              <div className="grid-scroll"><table className="grid"><thead><tr><th>مبلغ</th><th>وضعیت</th><th>تاریخ</th><th>شناسه تراکنش</th></tr></thead><tbody>
                {(u.invoices ?? []).map((i) => (
                  <tr key={i.id}><td><Link href={`/admin/payments/${i.id}`} style={{ fontWeight: 600 }}>{faNum(i.amountToman)} تومان</Link></td><td><Badge tone={INV[i.status]?.[1]}>{INV[i.status]?.[0] ?? i.status}</Badge></td><td>{faDateTime(i.createdAt)}</td><td className="ltr">{i.track ?? '—'}</td></tr>
                ))}
                {(u.invoices ?? []).length === 0 && <tr><td colSpan={4} className="grid-empty">پرداختی ثبت نشده.</td></tr>}
              </tbody></table></div>
            </section>
          )}
        </div>
      </div>

      <Sheet open={ask !== null} onClose={() => setAsk(null)} title={ask === 'block' ? 'این حساب مسدود شود؟' : 'اشتراک لغو شود؟'}
        footer={<button className="btn btn-primary btn-block" style={{ background: 'var(--coral)' }} disabled={busy || why.trim().length < 3} onClick={() => run(async () => {
          if (ask === 'block') await api(`/api/admin/users/${u.id}/block`, { method: 'POST', body: { blocked: true, reason: why } });
          else if (own) await api(`/api/admin/tenants/${own.tenantId}/revoke`, { method: 'POST', body: { reason: why } });
          setAsk(null);
        }, ask === 'block' ? 'حساب مسدود شد' : 'اشتراک لغو شد')}>{ask === 'block' ? 'مسدود کن' : 'لغو کن'}</button>}>
        <div className="stack">
          <p className="muted">{ask === 'block'
            ? 'کاربر فوراً از همه‌جا بیرون می‌افتد و دیگر نمی‌تواند وارد شود. پاسخ‌های خودکار پیج‌هایش تا پایان اشتراک ادامه دارد (برای قطع آن‌ها اشتراک را هم لغو کن).'
            : 'اشتراک همین الان تمام می‌شود و پاسخ‌های خودکار متوقف می‌شوند.'}</p>
          <div className="field"><label htmlFor="why">علت (الزامی، فقط مدیران می‌بینند)</label>
            <textarea id="why" className="textarea" rows={3} maxLength={200} value={why} onChange={(e) => setWhy(e.target.value)} /></div>
        </div>
      </Sheet>
    </>
  );
}
