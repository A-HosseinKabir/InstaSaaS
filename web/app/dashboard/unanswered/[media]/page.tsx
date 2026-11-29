'use client';

import { useParams } from 'next/navigation';
import { useCallback, useEffect, useState } from 'react';
import { api, errorText } from '@/lib/api';
import { useAccount } from '@/lib/account';
import { useAuth } from '@/lib/auth';
import { can } from '@/lib/perms';
import { faNum, relativeTime } from '@/lib/format';
import type { CommentRow } from '@/lib/types';
import { Avatar } from '@/components/AccountHeader';
import { Empty, ErrorBox, PageHeader, Sheet, Skeleton, useToast } from '@/components/ui';

type Via = 'Comment' | 'Dm';
const LIMIT: Record<Via, number> = { Comment: 300, Dm: 1000 };

export default function PostCommentsPage() {
  const { media } = useParams<{ media: string }>();
  const mediaId = media === 'unknown' ? '' : decodeURIComponent(media);
  const { selected, loading: accLoading } = useAccount();
  const { canEdit } = useAuth();
  const { toast } = useToast();
  const accId = selected?.id;
  const allowed = can(selected?.perms, 'UnansweredComments');

  const [items, setItems] = useState<CommentRow[] | null>(null);
  const [hasMore, setHasMore] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [target, setTarget] = useState<CommentRow | null>(null);
  const [via, setVia] = useState<Via>('Comment');
  const [text, setText] = useState('');
  const [busy, setBusy] = useState(false);

  const url = useCallback((skip: number) =>
    `/api/comments?accountId=${accId}&mediaId=${encodeURIComponent(mediaId)}&status=unanswered&skip=${skip}`, [accId, mediaId]);

  const load = useCallback(async () => {
    if (!accId || !allowed) return;
    try {
      const r = await api<{ items: CommentRow[]; hasMore: boolean }>(url(0));
      setItems(r.items); setHasMore(r.hasMore); setError(null);
    } catch (e) { setError(errorText(e)); }
  }, [accId, allowed, url]);

  useEffect(() => { void load(); }, [load]);

  async function more() {
    if (!items) return;
    try {
      const r = await api<{ items: CommentRow[]; hasMore: boolean }>(url(items.length));
      setItems((cur) => [...(cur ?? []), ...r.items.filter((n) => !(cur ?? []).some((c) => c.id === n.id))]);
      setHasMore(r.hasMore);
    } catch (e) { toast(errorText(e), 'err'); }
  }

  function openReply(c: CommentRow) { setTarget(c); setVia('Comment'); setText(''); }

  async function send() {
    if (!target) return;
    setBusy(true);
    try {
      await api(`/api/comments/${target.id}/reply`, { method: 'POST', body: { text: text.trim(), via } });
      setItems((cur) => (cur ?? []).filter((c) => c.id !== target.id));
      setTarget(null);
      toast(via === 'Comment' ? 'پاسخ زیر کامنت ارسال شد' : 'پیام خصوصی ارسال شد');
    } catch (e) { toast(errorText(e), 'err'); }
    finally { setBusy(false); }
  }

  return (
    <>
      <PageHeader title="کامنت‌های بی‌پاسخ" sub="هر کامنت را جواب بده؛ بعد از پاسخ از این لیست می‌رود." back="/dashboard/unanswered" />

      {accLoading || (allowed && items === null && !error) ? <Skeleton h={96} n={4} /> :
        !allowed ? <Empty title="دسترسی نداری" text="مالک پیج این بخش را برای تو باز نکرده است." /> :
        error ? <ErrorBox text={error} onRetry={() => void load()} /> :
        items && items.length === 0 ? <Empty title="کامنت بی‌پاسخی نیست" text="همهٔ کامنت‌های این پست جواب گرفته‌اند." /> : (
          <>
            <ul className="list">
              {items?.map((c) => (
                <li key={c.id} className="card stack cm-row">
                  <div className="item">
                    <Avatar acc={{ username: c.username || '?', profilePhotoUrl: null }} size={40} />
                    <span className="grow"><b className="ltr">{c.username ? `@${c.username}` : `کاربر ${c.fromId.slice(-4)}`}</b><span className="muted small" style={{ display: 'block' }}>{relativeTime(c.createdAt)}</span></span>
                    {canEdit && <button className="btn btn-sm btn-primary" onClick={() => openReply(c)}>پاسخ</button>}
                  </div>
                  <p className="cm-text">{c.text || '—'}</p>
                </li>
              ))}
            </ul>
            {hasMore && <button className="btn btn-ghost btn-block" onClick={() => void more()}>نمایش بیشتر</button>}
          </>
        )}

      <Sheet open={!!target} onClose={() => setTarget(null)} title="پاسخ به کامنت"
        footer={<button className="btn btn-primary btn-block" disabled={busy || !text.trim()} onClick={() => void send()}>{busy ? 'در حال ارسال…' : 'ارسال پاسخ'}</button>}>
        {target && (
          <>
            <p className="cm-quote"><b className="ltr">{target.username ? `@${target.username}` : 'کاربر'}</b>: {target.text}</p>
            <div className="seg" role="group" aria-label="نوع پاسخ">
              <button aria-pressed={via === 'Comment'} onClick={() => setVia('Comment')}>پاسخ عمومی</button>
              <button aria-pressed={via === 'Dm'} onClick={() => setVia('Dm')}>پیام خصوصی</button>
            </div>
            <p className="hint">{via === 'Comment' ? 'زیر همان کامنت و برای همه قابل دیدن است.' : 'در دایرکت برای او می‌رود. اینستاگرام فقط یک پیام خصوصی و تا ۷ روز بعد از کامنت اجازه می‌دهد.'}</p>
            <div className="field">
              <label htmlFor="rt">متن پاسخ</label>
              <textarea id="rt" className="textarea" maxLength={LIMIT[via]} value={text} onChange={(e) => setText(e.target.value)} placeholder="پاسخت را بنویس…" />
              <p className="hint">{faNum(text.length)} از {faNum(LIMIT[via])}</p>
            </div>
          </>
        )}
      </Sheet>
    </>
  );
}
