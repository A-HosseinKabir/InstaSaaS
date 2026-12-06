'use client';

import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { useEffect, useState } from 'react';
import { faNum } from '@/lib/format';
import { ErrorBox } from '@/components/ui';

export function useDebounced(value: string, ms = 350) {
  const [v, setV] = useState(value);
  useEffect(() => { const t = setTimeout(() => setV(value), ms); return () => clearTimeout(t); }, [value, ms]);
  return v;
}

export function Pager({ page, total, pageSize, onPage }: { page: number; total: number; pageSize: number; onPage: (p: number) => void }) {
  if (total <= pageSize) return null;
  return (
    <div className="row-2">
      <button className="btn btn-ghost" disabled={page <= 1} onClick={() => onPage(page - 1)}>قبلی</button>
      <button className="btn btn-ghost" disabled={page * pageSize >= total} onClick={() => onPage(page + 1)}>بعدی</button>
    </div>
  );
}

export function Bars({ data, label, unit }: { data: { day: string; v: number }[]; label: string; unit: string }) {
  const max = Math.max(1, ...data.map((d) => d.v));
  if (data.length === 0) return <p className="muted">هنوز داده‌ای نیست.</p>;
  return (
    <div className="admin-bars" role="img" aria-label={label}>
      {data.map((d) => <span key={d.day} title={`${d.day}: ${new Intl.NumberFormat('fa-IR').format(d.v)} ${unit}`} style={{ height: `${Math.max(4, (d.v / max) * 100)}%` }} />)}
    </div>
  );
}

export const SUB_STATUS: Record<string, string> = { Trial: 'آزمایشی', Active: 'فعال', Expired: 'منقضی', Cancelled: 'لغو شده' };
export const PAGE_STATUS: Record<string, [string, string]> = { Connected: ['متصل', 'badge-ok'], Disconnected: ['قطع', 'badge-err'], Problem: ['مشکل', 'badge-warn'] };
export const HISTORY_ACTION: Record<string, string> = { purchase: 'خرید', admin_grant: 'اعطا/تغییر پلن', admin_extend: 'تغییر مدت', admin_revoke: 'لغو' };

/* ---------- Metronic-style building blocks ---------- */
export function AdminHeader({ title, sub, action, crumbs }: { title: string; sub?: string; action?: React.ReactNode; crumbs?: [string, string?][] }) {
  return (
    <header className="ah">
      <div className="ah-text">
        <nav className="ah-crumbs" aria-label="مسیر">
          <Link href="/admin">مدیریت</Link>
          {(crumbs ?? []).map(([label, href]) => <span key={label}>/ {href ? <Link href={href}>{label}</Link> : label}</span>)}
          {!crumbs && <span>/ {title}</span>}
        </nav>
        <h1>{title}</h1>
        {sub && <p className="muted">{sub}</p>}
      </div>
      {action && <div className="ah-actions">{action}</div>}
    </header>
  );
}

export interface Col<T> { key: string; head: string; cell: (r: T) => React.ReactNode; w?: string; end?: boolean }

export function Pagination({ page, total, pageSize, onPage }: { page: number; total: number; pageSize: number; onPage: (p: number) => void }) {
  const pages = Math.max(1, Math.ceil(total / pageSize));
  const from = total === 0 ? 0 : (page - 1) * pageSize + 1;
  const to = Math.min(total, page * pageSize);
  const start = Math.max(1, Math.min(page - 2, pages - 4));
  const nums = Array.from({ length: Math.min(5, pages) }, (_, i) => start + i);
  return (
    <div className="pg">
      <span className="muted small">نمایش {faNum(from)} تا {faNum(to)} از {faNum(total)}</span>
      {pages > 1 && (
        <div className="pg-btns">
          <button disabled={page <= 1} onClick={() => onPage(page - 1)} aria-label="صفحهٔ قبل">‹</button>
          {nums.map((n) => <button key={n} aria-current={n === page ? 'page' : undefined} onClick={() => onPage(n)}>{faNum(n)}</button>)}
          <button disabled={page >= pages} onClick={() => onPage(page + 1)} aria-label="صفحهٔ بعد">›</button>
        </div>
      )}
    </div>
  );
}

// A card with a toolbar on top, a data table and a pagination footer (like Metronic's "data grid").
export function DataGrid<T>({ title, toolbar, cols, rows, rowKey, href, loading, error, onRetry, page, total, pageSize, onPage, empty }: {
  title: string; toolbar?: React.ReactNode; cols: Col<T>[]; rows: T[] | undefined; rowKey: (r: T) => string; href?: (r: T) => string;
  loading?: boolean; error?: string | null; onRetry?: () => void; page?: number; total?: number; pageSize?: number; onPage?: (p: number) => void; empty?: string;
}) {
  const router = useRouter();
  return (
    <section className="gridcard">
      <div className="gridcard-head"><h3>{title}{total !== undefined && <span className="gridcard-count">{faNum(total)}</span>}</h3><div className="gridcard-tools">{toolbar}</div></div>
      {error ? <div style={{ padding: 16 }}><ErrorBox text={error} onRetry={onRetry} /></div> : (
        <div className="grid-scroll">
          <table className="grid">
            <thead><tr>{cols.map((c) => <th key={c.key} style={{ width: c.w, textAlign: c.end ? 'end' : undefined }}>{c.head}</th>)}</tr></thead>
            <tbody>
              {loading && Array.from({ length: 6 }, (_, i) => <tr key={i} className="grid-skel">{cols.map((c) => <td key={c.key}><span /></td>)}</tr>)}
              {!loading && rows?.map((r) => (
                <tr key={rowKey(r)} className={href ? 'grid-click' : undefined} onClick={href ? () => router.push(href(r)) : undefined}>
                  {cols.map((c, i) => <td key={c.key} style={{ textAlign: c.end ? 'end' : undefined }}>{i === 0 && href ? <Link href={href(r)} className="grid-first" onClick={(e) => e.stopPropagation()}>{c.cell(r)}</Link> : c.cell(r)}</td>)}
                </tr>
              ))}
              {!loading && rows && rows.length === 0 && <tr><td colSpan={cols.length} className="grid-empty">{empty ?? 'موردی پیدا نشد.'}</td></tr>}
            </tbody>
          </table>
        </div>
      )}
      {page !== undefined && total !== undefined && pageSize !== undefined && onPage && !error && <Pagination page={page} total={total} pageSize={pageSize} onPage={onPage} />}
    </section>
  );
}

export function Avatar({ name, size = 36 }: { name: string; size?: number }) {
  const colors = [['#e9effd', '#1f4fd8'], ['#e8f6ee', '#1b7f4b'], ['#fdecc8', '#8a5a00'], ['#f3e8ff', '#7e22ce'], ['#ffe4e6', '#be123c'], ['#e0f2fe', '#0369a1']];
  const h = [...name].reduce((a, c) => a + c.charCodeAt(0), 0) % colors.length;
  const [bg, fg] = colors[h];
  return <span className="av" style={{ width: size, height: size, background: bg, color: fg, fontSize: size * 0.4 }} aria-hidden="true">{[...name.replace(/\D/g, '').slice(-2) || name].slice(0, 2).join('')}</span>;
}

export function Badge({ children, tone = '' }: { children: React.ReactNode; tone?: 'ok' | 'warn' | 'err' | 'brand' | '' }) {
  return <span className={`mb ${tone ? 'mb-' + tone : ''}`}>{children}</span>;
}

export function Tabs({ tabs, value, onChange }: { tabs: [string, string][]; value: string; onChange: (v: string) => void }) {
  return <div className="mtabs" role="tablist">{tabs.map(([k, l]) => <button key={k} role="tab" aria-selected={value === k} onClick={() => onChange(k)}>{l}</button>)}</div>;
}

// "label: value" rows for profile cards.
export function KV({ rows }: { rows: [string, React.ReactNode][] }) {
  return <dl className="kv">{rows.map(([k, v]) => <div key={k}><dt>{k}</dt><dd>{v ?? '—'}</dd></div>)}</dl>;
}

export function Stat({ label, value, note }: { label: string; value: React.ReactNode; note?: string }) {
  return <div className="card"><div className="muted small">{label}</div><div className="admin-n">{value}</div>{note && <div className="muted small">{note}</div>}</div>;
}
