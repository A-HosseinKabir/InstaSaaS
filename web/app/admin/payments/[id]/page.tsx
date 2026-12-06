'use client';

import Link from 'next/link';
import { useParams } from 'next/navigation';
import { useState } from 'react';
import { api, errorText } from '@/lib/api';
import { faDateTime, faNum } from '@/lib/format';
import { AdminHeader, Badge, KV } from '@/components/admin';
import { ErrorBox, Skeleton, useLoad, useToast } from '@/components/ui';

const ST: Record<string, [string, 'ok' | 'warn' | 'err']> = { Paid: ['موفق', 'ok'], Pending: ['در انتظار', 'warn'], Failed: ['ناموفق', 'err'] };
interface Detail { snapshot?: string | null; id: string; activated: boolean; status: string; createdAt: string; plan: string | null; owner: { ownerId?: string; phone: string; name: string | null } | null; amountToman: number; originalToman: number; discountToman: number;
  transactions: { id: string; gateway: string; authority: string | null; refId: string | null; success: boolean; createdAt: string; response: string | null }[] }

export default function AdminPaymentPage() {
  const { id } = useParams<{ id: string }>();
  const { toast } = useToast();
  const { data: d, loading, error, reload } = useLoad(() => api<Detail>(`/api/admin/payments/${id}`), [id]);
  const [busy, setBusy] = useState(false);
  const tm = (n: number) => `${faNum(n)} تومان`;
  const pretty = (s: string | null) => { if (!s) return '—'; try { return JSON.stringify(JSON.parse(s), null, 2); } catch { return s; } };

  async function activate() {
    setBusy(true);
    try { await api(`/api/admin/payments/${id}/activate`, { method: 'POST' }); toast('اشتراک فعال شد'); reload(); }
    catch (e) { toast(errorText(e), 'err'); } finally { setBusy(false); }
  }

  async function verify() {
    setBusy(true);
    try { const r = await api<{ outcome: string }>(`/api/admin/payments/${id}/verify`, { method: 'POST' }); toast(r.outcome === 'Paid' ? 'پرداخت تأیید و اشتراک فعال شد' : `نتیجهٔ استعلام: ${r.outcome}`); reload(); }
    catch (e) { toast(errorText(e), 'err'); } finally { setBusy(false); }
  }

  if (loading) return <><AdminHeader title="تراکنش" crumbs={[['تراکنش‌ها', '/admin/payments']]} /><Skeleton h={120} n={2} /></>;
  if (error || !d) return <ErrorBox text={error ?? 'خطا'} onRetry={reload} />;
  const hasTrack = d.transactions.some((t) => t.authority);

  return (
    <>
      <AdminHeader title={tm(d.amountToman)} crumbs={[['تراکنش‌ها', '/admin/payments'], ['جزئیات']]}
        action={d.status === 'Paid' && !d.activated ? <button className="btn btn-primary" disabled={busy} onClick={activate}>{busy ? 'در حال فعال‌سازی…' : 'فعال‌سازی اشتراک'}</button> : d.status !== 'Paid' && hasTrack && <button className="btn btn-primary" disabled={busy} onClick={verify}>{busy ? 'در حال استعلام…' : 'استعلام مجدد از درگاه'}</button>} />
      <div className="profile">
        <aside className="profile-side">
          <section className="card">
            <KV rows={[
              ['وضعیت', <Badge key="s" tone={ST[d.status]?.[1]}>{ST[d.status]?.[0] ?? d.status}</Badge>],
              ['اشتراک', d.status !== 'Paid' ? '—' : d.activated ? <Badge key="a" tone="ok">فعال شده</Badge> : <Badge key="a" tone="err">فعال نشده</Badge>],
              ['مبلغ پرداختی', tm(d.amountToman)],
              ['قیمت اصلی', tm(d.originalToman)],
              ['تخفیف', d.discountToman > 0 ? tm(d.discountToman) : '—'],
              ['پلن', d.plan ?? '—'],
              ['شرایط پلن هنگام خرید', d.snapshot ? <span key="sn" className="ltr" style={{ fontSize: 12 }}>{d.snapshot}</span> : '—'],
              ['تاریخ', faDateTime(d.createdAt)],
              ['کاربر', d.owner ? (d.owner.ownerId ? <Link key="o" href={`/admin/users/${d.owner.ownerId}`}>{d.owner.name ?? d.owner.phone}</Link> : <span className="ltr">{d.owner.phone}</span>) : '—'],
              ['شناسه', <span key="i" className="ltr" style={{ fontSize: 12 }}>{d.id}</span>],
            ]} />
          </section>
        </aside>
        <div className="profile-main">
          <section className="gridcard">
            <div className="gridcard-head"><h3>پاسخ‌های درگاه</h3></div>
            <div className="stack" style={{ padding: 16 }}>
              {d.transactions.length === 0 && <p className="muted">پاسخی از درگاه ثبت نشده.</p>}
              {d.transactions.map((t) => (
                <div key={t.id} className="stack">
                  <div className="muted small ltr">{t.gateway} · track {t.authority ?? '—'} · ref {t.refId ?? '—'} · {t.success ? 'success' : 'not verified'} · {faDateTime(t.createdAt)}</div>
                  <pre className="admin-diff ltr" style={{ whiteSpace: 'pre-wrap' }}>{pretty(t.response)}</pre>
                </div>
              ))}
            </div>
          </section>
        </div>
      </div>
    </>
  );
}
