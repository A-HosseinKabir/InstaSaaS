'use client';

import Link from 'next/link';
import { useParams } from 'next/navigation';
import { useCallback, useEffect, useRef, useState } from 'react';
import { api, errorText, uploadFile } from '@/lib/api';
import { useAuth } from '@/lib/auth';
import { displayName, LABELS } from '@/lib/inbox';
import { faDateTime, faNum } from '@/lib/format';
import { MAX_RECORD_SECONDS, startRecording, type Recording } from '@/lib/recorder';
import type { InboxLabelKey, InboxMessage, InboxThread } from '@/lib/types';
import { Avatar } from '@/components/AccountHeader';
import { IconAttach, IconBack, IconCheck, IconGhost, IconImage, IconMic, IconSend, IconTag, IconTrash, IconVideo } from '@/components/icons';
import { ErrorBox, Sheet, Spinner, useToast } from '@/components/ui';

const POLL_MS = 5000;

function Bubble({ m }: { m: InboxMessage }) {
  const out = m.direction === 'Out';
  return (
    <div className={`bub ${out ? 'bub-out' : 'bub-in'}`}>
      {m.storyUrl !== null && m.storyUrl !== undefined && <StoryRef url={m.storyUrl} />}
      {m.kind === 'image' && m.mediaUrl && (
        // eslint-disable-next-line @next/next/no-img-element
        <img className="msg-img" src={m.mediaUrl} alt="تصویر" loading="lazy" referrerPolicy="no-referrer" />
      )}
      {m.kind === 'video' && m.mediaUrl && <video className="msg-img" src={m.mediaUrl} controls preload="metadata" playsInline />}
      {m.kind === 'audio' && m.mediaUrl && <audio className="msg-audio" src={m.mediaUrl} controls preload="metadata" />}
      {m.kind === 'other' && !m.text && <span className="muted">📎 پیوست پشتیبانی‌نشده</span>}
      {m.text && <span className="bub-text">{m.text}</span>}
      <span className="bub-meta">
        {m.source === 'automation' && 'ربات · '}{m.source === 'instagram' && 'از اینستاگرام · '}{faDateTime(m.createdAt)}
      </span>
    </div>
  );
}

// "Replied to your story" header with the story preview (Instagram's CDN link expires, so a broken image just disappears).
function StoryRef({ url }: { url: string }) {
  const [bad, setBad] = useState(false);
  return (
    <span className="story-ref">
      {url && !bad && /* eslint-disable-next-line @next/next/no-img-element */ <img src={url} alt="" referrerPolicy="no-referrer" onError={() => setBad(true)} />}
      <span className="muted small">پاسخ به استوری</span>
    </span>
  );
}

export default function ThreadPage() {
  const { id } = useParams<{ id: string }>();
  const { canEdit } = useAuth();
  const { toast } = useToast();
  const [th, setTh] = useState<InboxThread | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const [text, setText] = useState('');
  const [busy, setBusy] = useState(false);
  const [labelOpen, setLabelOpen] = useState(false);
  const [attachOpen, setAttachOpen] = useState(false);
  const [rec, setRec] = useState<{ seconds: number } | null>(null);
  const recRef = useRef<Recording | null>(null);
  const bodyRef = useRef<HTMLDivElement>(null);
  const inputRef = useRef<HTMLTextAreaElement>(null);
  const imgIn = useRef<HTMLInputElement>(null);
  const vidIn = useRef<HTMLInputElement>(null);
  const stick = useRef(true);                 // follow new messages only while the user is at the bottom
  const lastCount = useRef(0);

  const load = useCallback(async (quiet: boolean) => {
    try {
      const r = await api<InboxThread>(`/api/inbox/conversations/${id}`);
      setTh(r); setErr(null);
    } catch (e) { if (!quiet) setErr(errorText(e)); }
  }, [id]);

  useEffect(() => { void load(false); }, [load]);
  useEffect(() => {
    const t = setInterval(() => { if (!document.hidden) void load(true); }, POLL_MS);
    return () => clearInterval(t);
  }, [load]);

  // Clears OUR unread counter only. Nothing is sent to Instagram, so the customer never sees "seen".
  const unread = th?.conversation.unread ?? 0;
  // Ghost mode OFF: tell Instagram the thread was seen, once per open.
  const seenSent = useRef(false);
  const ghostOff = th ? th.conversation.ghostMode === false : false;
  useEffect(() => {
    if (!ghostOff || !canEdit || seenSent.current) return;
    seenSent.current = true;
    api(`/api/inbox/conversations/${id}/seen`, { method: 'POST' }).catch((e) => toast(errorText(e), 'err'));
  }, [ghostOff, canEdit, id]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => { if (unread > 0) void api(`/api/inbox/conversations/${id}/read`, { method: 'POST' }).catch(() => undefined); }, [unread, id]);

  useEffect(() => {
    const n = th?.messages.length ?? 0;
    if (n !== lastCount.current && stick.current) bodyRef.current?.scrollTo({ top: bodyRef.current.scrollHeight });
    lastCount.current = n;
  }, [th?.messages.length]);

  useEffect(() => {
    if (!rec) return;
    const t = setInterval(() => setRec((r) => (r ? { seconds: r.seconds + 1 } : r)), 1000);
    return () => clearInterval(t);
  }, [rec !== null]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => () => recRef.current?.cancel(), []);
  useEffect(() => { if (rec && rec.seconds >= MAX_RECORD_SECONDS) void finishRecording(); }, [rec?.seconds]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => {
    const el = inputRef.current; if (!el) return;
    el.style.height = 'auto'; el.style.height = Math.min(120, el.scrollHeight) + 'px';
  }, [text]);

  async function post(type: 'Text' | 'Image' | 'Video' | 'Audio', content: string) {
    stick.current = true;
    await api(`/api/inbox/conversations/${id}/messages`, { method: 'POST', body: { type, content } });
    await load(true);
  }

  async function sendText() {
    const t = text.trim();
    if (!t || busy) return;
    setBusy(true);
    try { await post('Text', t); setText(''); }
    catch (e) { toast(errorText(e), 'err'); }
    finally { setBusy(false); inputRef.current?.focus(); }
  }

  async function sendFile(f: File | Blob, kind: 'image' | 'video' | 'audio', filename?: string) {
    setBusy(true);
    try {
      const url = await uploadFile(f, kind, filename, (w) => toast(w, 'err'));
      await post(kind === 'image' ? 'Image' : kind === 'video' ? 'Video' : 'Audio', url);
    } catch (e) { toast(errorText(e), 'err'); }
    finally { setBusy(false); }
  }

  async function startRec() {
    try { recRef.current = await startRecording(); setRec({ seconds: 0 }); }
    catch (e) { toast((e as Error).message, 'err'); }
  }
  function cancelRec() { recRef.current?.cancel(); recRef.current = null; setRec(null); }
  async function finishRecording() {
    const r = recRef.current; recRef.current = null;
    const secs = rec?.seconds ?? 0;
    setRec(null);
    if (!r) return;
    const blob = await r.stop();
    if (secs < 1) return;
    await sendFile(blob, 'audio', 'voice.wav');
  }

  async function toggleLabel(k: InboxLabelKey) {
    if (!th) return;
    const cur = th.conversation.labels;
    const next = cur.includes(k) ? cur.filter((x) => x !== k) : [...cur, k];
    setTh({ ...th, conversation: { ...th.conversation, labels: next } });     // optimistic
    try { await api(`/api/inbox/conversations/${id}/labels`, { method: 'PUT', body: { labels: next } }); }
    catch (e) { toast(errorText(e), 'err'); void load(true); }
  }

  if (err) return <div className="auth"><ErrorBox text={err} onRetry={() => void load(false)} /><Link href="/dashboard/inbox" className="btn btn-primary">بازگشت</Link></div>;
  if (!th) return <div style={{ minHeight: '100dvh', display: 'grid', placeItems: 'center' }}><Spinner /></div>;

  const c = th.conversation;
  const mm = (s: number) => `${faNum(Math.floor(s / 60))}:${faNum(String(s % 60).padStart(2, '0'))}`;

  return (
    <div className="chat-screen">
      <header className="chat-head">
        <Link href="/dashboard/inbox" className="icon-btn" aria-label="بازگشت به لیست دایرکت‌ها"><IconBack /></Link>
        <Avatar acc={{ username: c.username, profilePhotoUrl: c.profilePhotoUrl }} size={40} />
        <div className="grow">
          <b className="ltr" style={{ display: 'block' }}>{displayName(c)}</b>
          <span className="muted small ghost-sub">{c.ghostMode ? <><IconGhost style={{ width: 14, height: 14 }} /> حالت روح؛ دیده‌شدن ثبت نمی‌شود</> : 'حالت روح خاموش؛ پیام‌ها دیده‌شده می‌شوند'}</span>
        </div>
        {canEdit && <button className="icon-btn" onClick={() => setLabelOpen(true)} aria-label="برچسب‌ها"><IconTag /></button>}
      </header>

      {c.labels.length > 0 && (
        <div className="chips chat-labels">
          {c.labels.map((k) => <span key={k} className={`badge lbl lbl-${k}`}>{LABELS.find((l) => l.key === k)?.title}</span>)}
        </div>
      )}

      <div className="chat-body" ref={bodyRef}
        onScroll={(e) => { const el = e.currentTarget; stick.current = el.scrollHeight - el.scrollTop - el.clientHeight < 80; }}>
        {th.hasMore && <p className="muted small" style={{ textAlign: 'center' }}>فقط ۱۰۰ پیام آخر نمایش داده می‌شود.</p>}
        {th.messages.map((m) => <Bubble key={m.id} m={m} />)}
      </div>

      {!canEdit ? (
        <p className="chat-note">نقش «بیننده» فقط می‌تواند پیام‌ها را ببیند.</p>
      ) : !c.canReply ? (
        <p className="chat-note">پنجرهٔ پاسخ ۲۴ ساعته بسته است. اینستاگرام فقط تا ۲۴ ساعت بعد از آخرین پیام مشتری اجازهٔ پاسخ می‌دهد؛ با پیام بعدی مشتری دوباره باز می‌شود.</p>
      ) : rec ? (
        <div className="tg-bar tg-rec chat-bar" role="group" aria-label="ضبط ویس">
          <button className="icon-btn" onClick={cancelRec} aria-label="لغو ضبط"><IconTrash /></button>
          <span className="tg-dot" aria-hidden="true" />
          <span className="grow num" role="timer">{mm(rec.seconds)}</span>
          <button className="tg-send" onClick={() => void finishRecording()} aria-label="ارسال ویس"><IconSend /></button>
        </div>
      ) : (
        <div className="tg-bar chat-bar">
          <button className="icon-btn" onClick={() => setAttachOpen(true)} aria-label="ارسال عکس یا ویدیو" disabled={busy}><IconAttach /></button>
          <textarea ref={inputRef} className="tg-input" rows={1} placeholder="پیام…" aria-label="متن پیام" value={text}
            onChange={(e) => setText(e.target.value)} disabled={busy} />
          {text.trim()
            ? <button className="tg-send" onClick={() => void sendText()} disabled={busy} aria-label="ارسال"><IconSend /></button>
            : <button className="tg-send tg-mic" onClick={() => void startRec()} disabled={busy} aria-label="ضبط ویس"><IconMic /></button>}
        </div>
      )}

      <input ref={imgIn} type="file" accept="image/png,image/jpeg" hidden onChange={(e) => { const f = e.target.files?.[0]; e.target.value = ''; if (f) void sendFile(f, 'image'); }} />
      <input ref={vidIn} type="file" accept="video/mp4,video/quicktime,video/webm,video/ogg" hidden onChange={(e) => { const f = e.target.files?.[0]; e.target.value = ''; if (f) void sendFile(f, 'video'); }} />

      <Sheet open={attachOpen} onClose={() => setAttachOpen(false)} title="ارسال فایل">
        <div className="attach-grid" style={{ gridTemplateColumns: 'repeat(2, 1fr)' }}>
          <button onClick={() => { setAttachOpen(false); imgIn.current?.click(); }}><span className="item-ico"><IconImage /></span>عکس</button>
          <button onClick={() => { setAttachOpen(false); vidIn.current?.click(); }}><span className="item-ico"><IconVideo /></span>ویدیو</button>
        </div>
        <p className="hint">عکس تا ۸ مگابایت (PNG یا JPEG) و ویدیو تا ۲۵ مگابایت.</p>
      </Sheet>

      <Sheet open={labelOpen} onClose={() => setLabelOpen(false)} title="برچسب‌های این دایرکت"
        footer={<button className="btn btn-primary btn-block" onClick={() => setLabelOpen(false)}>تمام</button>}>
        <div className="stack" style={{ gap: 8 }} role="group" aria-label="برچسب‌ها">
          {LABELS.map((l) => {
            const on = c.labels.includes(l.key);
            return (
              <button key={l.key} className={`choice lbl-pick lbl-${l.key}`} role="checkbox" aria-checked={on} onClick={() => void toggleLabel(l.key)}>
                <span className="item-ico">{on ? <IconCheck /> : <IconTag />}</span>
                <span><b>{l.title}</b></span>
              </button>
            );
          })}
        </div>
      </Sheet>
    </div>
  );
}
