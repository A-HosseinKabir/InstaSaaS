'use client';

import Link from 'next/link';
import { useCallback, useEffect, useRef, useState } from 'react';
import { api, errorText } from '@/lib/api';
import { useAccount } from '@/lib/account';
import { useAuth } from '@/lib/auth';
import { displayName, FILTER_LABELS, labelTitle, LABELS } from '@/lib/inbox';
import { faNum, relativeTime } from '@/lib/format';
import type { InboxConversation, InboxLabelKey } from '@/lib/types';
import { Avatar } from '@/components/AccountHeader';
import PageBar from '@/components/PageBar';
import { IconFilter, IconPin, IconSearch, IconStar, IconTag } from '@/components/icons';
import { Empty, ErrorBox, Sheet, Skeleton, useToast } from '@/components/ui';

type Filter = 'all' | 'unanswered' | 'starred';
type FilterKey = InboxLabelKey | 'Answered';
const FILTERS: { key: Filter; label: string }[] = [
  { key: 'all', label: 'همه' }, { key: 'unanswered', label: 'بی‌پاسخ' }, { key: 'starred', label: 'نشان‌شده' },
];
const POLL_MS = 8000;
const HOLD_MS = 450;

/* ---- one row; a long press (or right click) opens the action menu ---- */
function Row({ c, canEdit, onMenu }: { c: InboxConversation; canEdit: boolean; onMenu: (c: InboxConversation, r: DOMRect) => void }) {
  const timer = useRef<number | undefined>(undefined);
  const fired = useRef(false);
  const from = useRef<{ x: number; y: number } | null>(null);
  const clear = () => { window.clearTimeout(timer.current); timer.current = undefined; };
  const open = (el: HTMLElement) => { fired.current = true; navigator.vibrate?.(15); onMenu(c, el.getBoundingClientRect()); };

  return (
    <Link href={`/dashboard/inbox/${c.id}`} className={`inbox-row ${c.unread > 0 ? 'unread' : ''}`} draggable={false}
      onPointerDown={(e) => {
        if (!canEdit || e.button > 0) return;
        fired.current = false; from.current = { x: e.clientX, y: e.clientY };
        const el = e.currentTarget; timer.current = window.setTimeout(() => open(el), HOLD_MS);
      }}
      onPointerMove={(e) => { if (from.current && Math.hypot(e.clientX - from.current.x, e.clientY - from.current.y) > 8) clear(); }}
      onPointerUp={clear} onPointerLeave={clear} onPointerCancel={clear}
      onContextMenu={(e) => { if (!canEdit) return; e.preventDefault(); clear(); if (!fired.current) open(e.currentTarget); }}
      onClick={(e) => { if (fired.current) { e.preventDefault(); fired.current = false; } }}>
      <Avatar acc={{ username: c.username, profilePhotoUrl: c.profilePhotoUrl }} size={52} />
      <span className="grow">
        <span className="inbox-top">
          <b className="inbox-name ltr">{displayName(c)}</b>
          <span className="inbox-time muted small">
            {c.pinned && <IconPin className="mini" aria-label="پین‌شده" />}
            {c.starred && <IconStar className="mini star-on" aria-label="نشان‌شده" />}
            {relativeTime(c.lastAt)}
          </span>
        </span>
        <span className="inbox-prev">{c.lastDirection === 'Out' && <span className="muted">شما: </span>}{c.lastPreview}</span>
        {c.labels.length > 0 && <span className="inbox-labels">{c.labels.map((k) => <span key={k} className={`badge lbl lbl-${k}`}>{labelTitle(k)}</span>)}</span>}
      </span>
      {c.unread > 0 && <span className="unread-dot" aria-label={`${faNum(c.unread)} پیام نخوانده`}>{faNum(c.unread)}</span>}
    </Link>
  );
}

/* ---- checkbox sheet used for both "filter by label" and "label this conversation" ---- */
function LabelSheet({ open, title, options, initial, withAll, onClose, onConfirm }: {
  open: boolean; title: string; options: { key: FilterKey; title: string }[]; initial: FilterKey[]; withAll: boolean;
  onClose: () => void; onConfirm: (v: FilterKey[]) => void;
}) {
  const [sel, setSel] = useState<FilterKey[]>(initial);
  useEffect(() => { if (open) setSel(initial); }, [open]); // eslint-disable-line react-hooks/exhaustive-deps
  const all = options.every((o) => sel.includes(o.key));
  const toggle = (k: FilterKey) => setSel((s) => (s.includes(k) ? s.filter((x) => x !== k) : [...s, k]));
  return (
    <Sheet open={open} onClose={onClose} title={title}
      footer={<button className="btn btn-primary btn-block" onClick={() => onConfirm(sel)}>تایید</button>}>
      <div className="lbl-list" role="group" aria-label={title}>
        {withAll && (
          <button className="lbl-opt" role="checkbox" aria-checked={all} onClick={() => setSel(all ? [] : options.map((o) => o.key))}>
            <span className="grow">همهٔ برچسب‌ها</span><span className="cbx" />
          </button>
        )}
        {options.map((o) => (
          <button key={o.key} className={`lbl-opt lbl-${o.key}`} role="checkbox" aria-checked={sel.includes(o.key)} onClick={() => toggle(o.key)}>
            <span className="grow">{o.title}</span><span className="lbl-dot" /><span className="cbx" />
          </button>
        ))}
      </div>
    </Sheet>
  );
}

export default function InboxPage() {
  const { selected, loading: accLoading } = useAccount();
  const { canEdit } = useAuth();
  const { toast } = useToast();
  const accId = selected?.id;
  const [filter, setFilter] = useState<Filter>('all');
  const [labels, setLabels] = useState<FilterKey[]>([]);
  const [qInput, setQInput] = useState('');
  const [q, setQ] = useState('');
  const [items, setItems] = useState<InboxConversation[] | null>(null);
  const [hasMore, setHasMore] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [moreBusy, setMoreBusy] = useState(false);
  const [filterOpen, setFilterOpen] = useState(false);
  const [menu, setMenu] = useState<{ c: InboxConversation; top: number } | null>(null);
  const [assign, setAssign] = useState<InboxConversation | null>(null);
  const seq = useRef(0);

  useEffect(() => { const t = setTimeout(() => setQ(qInput.trim()), 350); return () => clearTimeout(t); }, [qInput]);

  const url = useCallback((skip: number) => {
    const p = new URLSearchParams({ accountId: accId ?? '', filter, skip: String(skip) });
    if (labels.length) p.set('labels', labels.join(','));
    if (q) p.set('q', q);
    return `/api/inbox/conversations?${p}`;
  }, [accId, filter, labels, q]);

  const load = useCallback(async (quiet: boolean) => {
    if (!accId) return;
    const my = ++seq.current;
    try {
      const r = await api<{ items: InboxConversation[]; hasMore: boolean }>(url(0));
      if (my !== seq.current) return;
      setItems(r.items); setHasMore(r.hasMore); setError(null);
    } catch (e) { if (!quiet && my === seq.current) setError(errorText(e)); }
  }, [accId, url]);

  useEffect(() => { setItems(null); void load(false); }, [load]);
  useEffect(() => {
    const t = setInterval(() => { if (!document.hidden) void load(true); }, POLL_MS);
    return () => clearInterval(t);
  }, [load]);

  async function more() {
    if (!items) return;
    setMoreBusy(true);
    try {
      const r = await api<{ items: InboxConversation[]; hasMore: boolean }>(url(items.length));
      setItems((cur) => [...(cur ?? []), ...r.items.filter((n) => !(cur ?? []).some((c) => c.id === n.id))]);
      setHasMore(r.hasMore);
    } catch (e) { setError(errorText(e)); }
    finally { setMoreBusy(false); }
  }

  async function patch(c: InboxConversation, body: { starred?: boolean; pinned?: boolean }) {
    setMenu(null);
    try { await api(`/api/inbox/conversations/${c.id}/flags`, { method: 'PUT', body }); await load(true); }
    catch (e) { toast(errorText(e), 'err'); }
  }

  async function saveLabels(c: InboxConversation, v: FilterKey[]) {
    setAssign(null);
    const keys = v.filter((k): k is InboxLabelKey => k !== 'Answered');
    try { await api(`/api/inbox/conversations/${c.id}/labels`, { method: 'PUT', body: { labels: keys } }); await load(true); }
    catch (e) { toast(errorText(e), 'err'); }
  }

  const filtering = filter !== 'all' || labels.length > 0 || !!q;

  return (
    <>
      <PageBar ghost />

      <div className="search-row">
        <div className="search grow">
          <IconSearch />
          <input className="input" type="search" placeholder="جستجو…" aria-label="جستجو در نام کاربر و متن پیام‌ها"
            value={qInput} onChange={(e) => setQInput(e.target.value)} />
        </div>
        <button className="icon-btn filter-btn" onClick={() => setFilterOpen(true)} aria-label="فیلتر برچسب‌ها" aria-haspopup="dialog">
          <IconFilter />{labels.length > 0 && <span className="filter-count">{faNum(labels.length)}</span>}
        </button>
      </div>

      <div className="seg" role="radiogroup" aria-label="فیلتر دایرکت‌ها">
        {FILTERS.map((f) => (
          <button key={f.key} role="radio" aria-checked={filter === f.key} aria-pressed={filter === f.key} onClick={() => setFilter(f.key)}>{f.label}</button>
        ))}
      </div>

      {accLoading || (accId && items === null && !error) ? <Skeleton h={72} n={5} /> :
        !selected ? <Empty title="پیجی وصل نیست" text="بعد از وصل کردن پیج، دایرکت‌ها اینجا نمایش داده می‌شوند."
          action={<Link href="/dashboard/accounts" className="btn btn-primary">وصل کردن پیج</Link>} /> :
        error ? <ErrorBox text={error} onRetry={() => void load(false)} /> :
        items && items.length === 0 ? (
          filtering
            ? <Empty title="چیزی پیدا نشد" text="فیلتر یا جستجو را تغییر بده." />
            : <Empty title="هنوز دایرکتی نیامده" text="از وقتی این بخش فعال شده، پیام‌های تازه همین‌جا ذخیره می‌شوند. پیام‌های قدیمی‌تر نمایش داده نمی‌شوند." />
        ) : (
          <>
            <ul className="inbox-list">
              {items?.map((c) => (
                <li key={c.id}>
                  <Row c={c} canEdit={canEdit} onMenu={(cc, r) => setMenu({ c: cc, top: Math.min(r.bottom + 6, window.innerHeight - 200) })} />
                </li>
              ))}
            </ul>
            {hasMore && <button className="btn btn-ghost btn-block" onClick={() => void more()} disabled={moreBusy}>{moreBusy ? 'کمی صبر کن…' : 'نمایش بیشتر'}</button>}
          </>
        )}

      {menu && (
        <>
          <div className="menu-backdrop" onClick={() => setMenu(null)} aria-hidden="true" />
          <div className="row-menu" style={{ top: menu.top }} role="menu" aria-label="گزینه‌های گفتگو">
            <button role="menuitem" onClick={() => void patch(menu.c, { starred: !menu.c.starred })}><IconStar style={menu.c.starred ? { fill: 'currentColor' } : undefined} />{menu.c.starred ? 'برداشتن نشان' : 'نشان کردن'}</button>
            <button role="menuitem" onClick={() => void patch(menu.c, { pinned: !menu.c.pinned })}><IconPin />{menu.c.pinned ? 'برداشتن پین' : 'پین کردن'}</button>
            <button role="menuitem" onClick={() => { const c = menu.c; setMenu(null); setAssign(c); }}><IconTag />برچسب‌گذاری</button>
          </div>
        </>
      )}

      <LabelSheet open={filterOpen} title="برچسب موردنظر را انتخاب کنید" options={FILTER_LABELS} initial={labels} withAll
        onClose={() => setFilterOpen(false)} onConfirm={(v) => { setLabels(v); setFilterOpen(false); }} />
      <LabelSheet open={!!assign} title="برچسب‌های این گفتگو" options={LABELS} initial={assign?.labels ?? []} withAll={false}
        onClose={() => setAssign(null)} onConfirm={(v) => assign && void saveLabels(assign, v)} />
    </>
  );
}
