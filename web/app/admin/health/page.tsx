'use client';

import { useEffect } from 'react';
import { api } from '@/lib/api';
import { faDateTime, faNum } from '@/lib/format';
import { AdminHeader, Badge } from '@/components/admin';
import { ErrorBox, Skeleton, useLoad } from '@/components/ui';

interface Svc { key: string; name: string; state: 'ok' | 'warn' | 'err'; detail: string; at: string | null }
interface Health { overall: 'ok' | 'warn' | 'err'; services: Svc[]; queue: { pending: number; processing: number; failed: number; lagSeconds: number } | null }
const LABEL = { ok: 'سالم', warn: 'نیاز به توجه', err: 'مشکل' } as const;

export default function AdminHealth() {
  const { data, loading, error, reload } = useLoad(() => api<Health>('/api/admin/health'));
  useEffect(() => { const t = setInterval(reload, 30000); return () => clearInterval(t); }, [reload]);

  return (
    <>
      <AdminHeader title="سلامت سرویس‌ها" sub="وضعیت پایگاه داده، پردازشگر، وب‌هوک و سرویس‌های بیرونی؛ هر ۳۰ ثانیه تازه می‌شود."
        action={<button className="btn btn-ghost" onClick={reload}>بررسی دوباره</button>} />
      {loading && !data ? <Skeleton h={72} n={5} /> : error || !data ? <ErrorBox text={error ?? 'خطا'} onRetry={reload} /> : (
        <>
          <section className="card row" style={{ justifyContent: 'space-between', gap: 12, flexWrap: 'wrap' }}>
            <div><h3>{data.overall === 'ok' ? 'همه‌چیز سالم است' : data.overall === 'warn' ? 'چند مورد نیاز به توجه دارد' : 'مشکل جدی وجود دارد'}</h3>
              <p className="muted small">«سالم» یعنی در ۲۴ ساعت اخیر خطای تازه‌ای ثبت نشده؛ این صفحه تماس زنده با سرویس‌های بیرونی نمی‌گیرد.</p></div>
            <Badge tone={data.overall}>{LABEL[data.overall]}</Badge>
          </section>
          {data.queue && (
            <div className="admin-tiles">
              {([['در انتظار پردازش', data.queue.pending], ['در حال پردازش', data.queue.processing], ['ناموفق', data.queue.failed], ['تأخیر قدیمی‌ترین (ثانیه)', data.queue.lagSeconds]] as [string, number][]).map(([l, n]) => (
                <div key={l} className="card"><div className="muted small">{l}</div><div className="admin-n">{faNum(n)}</div></div>
              ))}
            </div>
          )}
          <section className="gridcard">
            <div className="gridcard-head"><h3>سرویس‌ها</h3></div>
            <div className="grid-scroll"><table className="grid"><thead><tr><th>سرویس</th><th>وضعیت</th><th>توضیح</th><th>زمان</th></tr></thead><tbody>
              {data.services.map((s) => (
                <tr key={s.key}><td><b>{s.name}</b></td><td><Badge tone={s.state}>{LABEL[s.state]}</Badge></td><td>{s.detail}</td><td>{s.at ? faDateTime(s.at) : '—'}</td></tr>
              ))}
            </tbody></table></div>
          </section>
        </>
      )}
    </>
  );
}
