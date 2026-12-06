'use client';

import { useState } from 'react';
import { api, errorText } from '@/lib/api';
import { useAuth } from '@/lib/auth';
import { faDate, faNum, toman } from '@/lib/format';
import { useQuery } from '@/lib/useQuery';
import type { Invoice, Plan, PlansResponse, Quote, Subscription } from '@/lib/types';
import { IconCheck } from '@/components/icons';
import { ErrorBox, Notice, PageHeader, Skeleton, useLoad, useToast } from '@/components/ui';

const BANNERS: Record<string, { kind: 'ok' | 'warn' | 'err'; text: string }> = {
  success: { kind: 'ok', text: 'پرداخت انجام شد و اشتراکت فعال است. ممنون! 🎉' },
  pending: { kind: 'warn', text: 'پرداخت در حال بررسی است. اگر پول از حسابت کم شده، تا چند دقیقهٔ دیگر خودکار فعال می‌شود.' },
  review: { kind: 'warn', text: 'مبلغ پرداخت‌شده با فاکتور هم‌خوانی نداشت و برای بررسی ثبت شد. با پشتیبانی تماس بگیر.' },
  failed: { kind: 'err', text: 'پرداخت انجام نشد. اگر پولی کم شده، تا ۷۲ ساعت به حسابت برمی‌گردد. می‌توانی دوباره امتحان کنی.' },
};
const STATUS_LABEL = { Pending: 'در انتظار', Paid: 'پرداخت‌شده', Failed: 'ناموفق' } as const;

export default function BillingPage() {
  const { isOwner } = useAuth();
  const { toast } = useToast();
  const q = useQuery();
  const [busy, setBusy] = useState<string | null>(null);
  const { data, loading, error, reload } = useLoad(async () => {
    const [pr, sub] = await Promise.all([api<PlansResponse>('/api/billing/plans', { auth: false }), api<Subscription>('/api/billing/subscription')]);
    const invoices = isOwner ? await api<Invoice[]>('/api/billing/invoices').catch(() => []) : [];
    return { plans: pr.plans, featureList: pr.features, sub, invoices };
  }, [isOwner]);

  const [code, setCode] = useState('');
  const [quotes, setQuotes] = useState<Record<string, Quote>>({});

  async function applyCode() {
    const c = code.trim();
    if (!c || !data) { setQuotes({}); return; }
    try {
      const out: Record<string, Quote> = {};
      await Promise.all(data.plans.map(async (p) => { out[p.id] = await api<Quote>(`/api/billing/quote?planId=${p.id}&code=${encodeURIComponent(c)}`); }));
      setQuotes(out);
      const bad = Object.values(out).find((x) => x.couponError);
      if (bad && Object.values(out).every((x) => x.couponError)) toast(bad.couponError!, 'err'); else toast('کد تخفیف اعمال شد');
    } catch (e) { toast(errorText(e), 'err'); }
  }

  async function buy(plan: Plan) {
    setBusy(plan.id);
    try {
      const r = await api<{ paymentUrl: string | null; activated: boolean }>('/api/billing/checkout', { method: 'POST', body: { planId: plan.id, code: code.trim() || null } });
      if (r.activated || !r.paymentUrl) { toast('پلن فعال شد 🎉'); setBusy(null); reload(); return; }
      window.location.href = r.paymentUrl;
    } catch (e) { toast(errorText(e), 'err'); setBusy(null); }
  }

  const banner = q.status ? BANNERS[q.status] : undefined;

  return (
    <>
      <PageHeader title="اشتراک و پرداخت" back="/dashboard/settings" />
      {banner && <Notice kind={banner.kind}>{banner.text}</Notice>}

      {loading ? <><Skeleton h={90} /><Skeleton h={220} n={2} /></> : error || !data ? <ErrorBox text={error ?? 'خطا'} onRetry={reload} /> : (
        <>
          <section className="card bubble-card">
            <div className="muted small">وضعیت فعلی</div>
            <h3>{data.sub.status === 'Trial' ? 'دورهٔ آزمایشی' : data.sub.plan ?? 'بدون پلن'}</h3>
            <p className="muted" style={{ marginTop: 4 }}>
              {data.sub.expireDate
                ? data.sub.status === 'Expired' ? `در تاریخ ${faDate(data.sub.expireDate)} تمام شد.` : `تا ${faDate(data.sub.expireDate)} (${faNum(data.sub.daysLeft ?? 0)} روز دیگر)`
                : '—'}
            </p>
            <ul className="muted small" style={{ marginTop: 8, display: 'grid', gap: 2 }}>
              <li>پیج‌ها: {faNum(data.sub.usage.accounts)} از {faNum(data.sub.limits.maxAccounts)}</li>
              <li>اتوماسیون فعال: {faNum(data.sub.usage.activeAutomations)} از {faNum(data.sub.limits.maxActiveAutomations)}</li>
              <li>پاسخ‌های هوشمند این ماه: {faNum(data.sub.usage.repliesThisMonth)}{data.sub.limits.maxRepliesPerMonth == null ? ' (نامحدود)' : ` از ${faNum(data.sub.limits.maxRepliesPerMonth)}`}</li>
            </ul>
          </section>

          {!isOwner && <Notice kind="info">پرداخت فقط توسط مالک حساب انجام می‌شود.</Notice>}

          <h2>پلن‌ها</h2>
          {isOwner && (
            <div className="row" style={{ gap: 8 }}>
              <input className="input ltr" placeholder="کد تخفیف دارید؟" value={code} onChange={(e) => { setCode(e.target.value.toUpperCase()); setQuotes({}); }} aria-label="کد تخفیف" />
              <button className="btn" onClick={applyCode} disabled={!code.trim()}>اعمال</button>
            </div>
          )}
          {data.plans.length === 0 ? <Notice kind="warn">هنوز پلنی تعریف نشده است.</Notice> : (
            <ul className="list">
              {data.plans.map((p) => {
                const current = data.sub.plan === p.name && data.sub.status === 'Active';
                return (
                  <li key={p.id} className="card plan">
                    <div className="row" style={{ justifyContent: 'space-between' }}>
                      <h3>{p.name}</h3>
                      {current && <span className="badge badge-ok">پلن فعلی شما</span>}
                    </div>
                    {p.description && <p className="muted small">{p.description}</p>}
                    {(() => {
                      const qt = quotes[p.id];
                      const final = qt && !qt.couponError ? qt.final : p.finalRial;
                      return (
                        <div className="plan-price">
                          {final < p.priceRial && <s className="muted small">{toman(p.priceRial)} </s>}
                          {final === 0 ? 'رایگان' : toman(final)} <span className="muted small">/ {faNum(p.durationDays)} روز</span>
                          {p.discountPercent > 0 && <span className="badge badge-ok" style={{ marginInlineStart: 8 }}>{faNum(p.discountPercent)}٪ تخفیف</span>}
                          {qt?.couponError && <div className="field-err small">{qt.couponError}</div>}
                        </div>
                      );
                    })()}
                    <ul>
                      <li><IconCheck /> {faNum(p.maxInstagramAccounts)} پیج اینستاگرام</li>
                      <li><IconCheck /> {faNum(p.maxAutomations)} اتوماسیون فعال</li>
                      <li><IconCheck /> {p.maxRepliesPerMonth == null ? 'پاسخ هوشمند نامحدود' : `${faNum(p.maxRepliesPerMonth)} پاسخ هوشمند در ماه`}</li>
                      {data.featureList.filter((f) => p.features.includes(f.key)).map((f) => <li key={f.key}><IconCheck /> {f.title}</li>)}
                    </ul>
                    {isOwner && (
                      <button className={`btn ${current ? 'btn-ghost' : 'btn-primary'} btn-block`} disabled={busy !== null} onClick={() => buy(p)}>
                        {busy === p.id ? 'در حال انتقال به درگاه…' : current ? 'تمدید' : 'خرید این پلن'}
                      </button>
                    )}
                  </li>
                );
              })}
            </ul>
          )}
          <p className="hint">پرداخت از درگاه امن زیبال انجام می‌شود. اطلاعات کارتت پیش ما نمی‌ماند.</p>

          {isOwner && data.invoices.length > 0 && (
            <section>
              <h2 style={{ marginBottom: 10 }}>فاکتورها</h2>
              <ul className="list">
                {data.invoices.map((i) => (
                  <li key={i.id} className="card row" style={{ justifyContent: 'space-between' }}>
                    <div><b>{toman(i.amountRial)}</b>{i.discountRial > 0 && <span className="muted small"> (تخفیف {toman(i.discountRial)})</span>}<div className="muted small">{faDate(i.createdAt)}</div></div>
                    <span className={`badge ${i.status === 'Paid' ? 'badge-ok' : i.status === 'Failed' ? 'badge-err' : 'badge-warn'}`}>{STATUS_LABEL[i.status]}</span>
                  </li>
                ))}
              </ul>
            </section>
          )}
        </>
      )}
    </>
  );
}
