'use client';

import { useEffect, useRef, useState } from 'react';
import { errorText, uploadFile } from '@/lib/api';
import { faNum } from '@/lib/format';
import { MAX_BUTTON_TITLE, MAX_BUTTONS, MAX_RESPONSES, MAX_TEXT } from '@/lib/keyword';
import { buttonMessage, isHttps, mediaMessage, parseButtons, parseShowcase, showcaseMessage, toDrafts, type BtnDraft } from '@/lib/messages';
import { startRecording, MAX_RECORD_SECONDS, type Recording } from '@/lib/recorder';
import type { ResponseDto, ShowcaseContent } from '@/lib/types';
import { IconAttach, IconCheck, IconClose, IconDown, IconEdit, IconImage, IconLink, IconMic, IconSend, IconShowcase, IconTrash, IconUp, IconVideo } from './icons';
import MessageBubble from './MessageBubble';
import ShowcaseEditor from './ShowcaseEditor';
import { Sheet, useToast } from './ui';

type BtnSheet = { index: number | null; draft: BtnDraft; err: string };
const emptyBtn = (): BtnDraft => ({ kind: 'link', title: '', value: '' });

// Telegram-style message builder: the chat is the list of messages (top to bottom = send order);
// the bar at the bottom adds new ones (text / voice / photo / video / showcase). Tap a bubble to edit, delete or move it.
export default function MessageBuilder({ value, onChange, firstHint }: { value: ResponseDto[]; onChange: (v: ResponseDto[]) => void; firstHint?: string }) {
  const { toast } = useToast();
  const [text, setText] = useState('');
  const [menu, setMenu] = useState<number | null>(null);
  const [attachOpen, setAttachOpen] = useState(false);
  const [showcase, setShowcase] = useState<{ index: number | null; initial: ShowcaseContent | null } | null>(null);
  const [btns, setBtns] = useState<BtnDraft[]>([]);          // buttons of the message being composed
  const [editIdx, setEditIdx] = useState<number | null>(null); // index of the message being edited in the composer
  const [btnSheet, setBtnSheet] = useState<BtnSheet | null>(null);
  const inputRef = useRef<HTMLTextAreaElement>(null);
  const [uploading, setUploading] = useState(0);
  const [rec, setRec] = useState<{ seconds: number } | null>(null);
  const recRef = useRef<Recording | null>(null);
  const imgIn = useRef<HTMLInputElement>(null);
  const vidIn = useRef<HTMLInputElement>(null);
  const replaceIdx = useRef<number | null>(null);
  const chatEnd = useRef<HTMLDivElement>(null);
  const full = value.length >= MAX_RESPONSES;

  useEffect(() => { chatEnd.current?.scrollIntoView({ block: 'end' }); }, [value.length, uploading]);
  useEffect(() => {
    if (!rec) return;
    const t = setInterval(() => setRec((r) => (r ? { seconds: r.seconds + 1 } : r)), 1000);
    return () => clearInterval(t);
  }, [rec !== null]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => () => recRef.current?.cancel(), []);
  useEffect(() => { if (rec && rec.seconds >= MAX_RECORD_SECONDS) void finishRecording(); }, [rec?.seconds]); // eslint-disable-line react-hooks/exhaustive-deps

  const put = (m: ResponseDto, index: number | null) => {
    if (index === null) onChange([...value, m]); else onChange(value.map((x, i) => (i === index ? m : x)));
  };

  function fit() {
    const el = inputRef.current; if (!el) return;
    el.style.height = 'auto'; el.style.height = Math.min(120, el.scrollHeight) + 'px';
  }
  useEffect(fit, [text]);

  function resetComposer() { setText(''); setBtns([]); setEditIdx(null); }

  function sendText() {
    const t = text.trim();
    if (!t) { if (btns.length) toast('برای دکمه‌ها اول متن پیام را بنویس.', 'err'); return; }
    if (t.length > MAX_TEXT) { toast(`متن حداکثر ${faNum(MAX_TEXT)} حرف باشد.`, 'err'); return; }
    if (editIdx === null && full) { toast(`حداکثر ${faNum(MAX_RESPONSES)} پیام می‌توانی بسازی.`, 'err'); return; }
    put(buttonMessage(t, btns), editIdx);
    resetComposer();
  }

  /* ---- button (link / text) under the message being composed ---- */
  function saveBtn() {
    if (!btnSheet) return;
    const { draft, index } = btnSheet;
    const title = draft.title.trim(), val = draft.kind === 'text' ? title : draft.value.trim();
    let err = '';
    if (!title || title.length > MAX_BUTTON_TITLE) err = `عنوان دکمه ۱ تا ${faNum(MAX_BUTTON_TITLE)} حرف باشد.`;
    else if (draft.kind === 'link' && !isHttps(val)) err = 'لینک باید با https شروع شود.';
    if (err) return setBtnSheet({ ...btnSheet, err });
    setBtns(index === null ? [...btns, { ...draft, title, value: val }] : btns.map((b, i) => (i === index ? { ...draft, title, value: val } : b)));
    setBtnSheet(null);
  }

  async function upload(f: File | Blob, kind: 'image' | 'video' | 'audio', filename?: string) {
    const idx = replaceIdx.current; replaceIdx.current = null;
    if (idx === null && full) { toast(`حداکثر ${faNum(MAX_RESPONSES)} پیام می‌توانی بسازی.`, 'err'); return; }
    setUploading((n) => n + 1);
    try {
      const url = await uploadFile(f, kind, filename, (w) => toast(w, 'err'));
      put(mediaMessage(kind === 'image' ? 'Image' : kind === 'video' ? 'Video' : 'Audio', url), idx);
    } catch (e) { toast(errorText(e), 'err'); }
    finally { setUploading((n) => n - 1); }
  }

  async function startRec() {
    if (full) { toast(`حداکثر ${faNum(MAX_RESPONSES)} پیام می‌توانی بسازی.`, 'err'); return; }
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
    await upload(blob, 'audio', 'voice.wav');
  }

  /* ---- bubble menu actions ---- */
  const cur = menu !== null ? value[menu] : null;
  const move = (dir: -1 | 1) => {
    if (menu === null) return;
    const j = menu + dir;
    if (j < 0 || j >= value.length) return;
    if (editIdx !== null) resetComposer();
    const l = [...value]; [l[menu], l[j]] = [l[j], l[menu]];
    onChange(l); setMenu(j);
  };
  function startEdit() {
    if (menu === null || !cur) return;
    if (cur.messageType === 'Text' || cur.messageType === 'Button') {
      // Telegram-style: the message goes back into the input box (with its buttons) and is edited right there.
      setEditIdx(menu); setText(cur.messageType === 'Text' ? cur.content : parseButtons(cur)?.message ?? '');
      setBtns(cur.messageType === 'Button' ? toDrafts(parseButtons(cur)) : []);
      setTimeout(() => { inputRef.current?.focus(); fit(); }, 50);
    } else if (cur.messageType === 'Showcase') setShowcase({ index: menu, initial: parseShowcase(cur) });
    else { replaceIdx.current = menu; (cur.messageType === 'Image' ? imgIn : vidIn).current?.click(); }
    setMenu(null);
  }
  function removeAt(i: number) {
    if (editIdx !== null) resetComposer();
    onChange(value.filter((_, k) => k !== i));
  }

  const mm = (s: number) => `${faNum(Math.floor(s / 60))}:${faNum(String(s % 60).padStart(2, '0'))}`;
  const editable = cur?.messageType !== 'Audio';

  return (
    <div className="tg">
      <div className="tg-chat">
        {value.length === 0 && uploading === 0 && (
          <div className="tg-hint">{firstHint ?? 'اولین پیام را پایین بنویس. می‌توانی متن، ویس، عکس، ویدیو و ویترین بفرستی.'}</div>
        )}
        {value.map((r, i) => (
          <button key={i} type="button" className={`tg-msg ${r.messageType !== 'Text' && r.messageType !== 'Button' ? 'tg-media' : ''}`} onClick={() => setMenu(i)} aria-label={`پیام ${faNum(i + 1)}. برای ویرایش یا حذف بزن`}>
            <MessageBubble r={r} />
            <span className="tg-n">{faNum(i + 1)}</span>
          </button>
        ))}
        {uploading > 0 && <div className="tg-msg tg-wait" role="status">در حال آپلود…</div>}
        <div ref={chatEnd} />
      </div>

      {rec ? (
        <div className="tg-bar tg-rec" role="group" aria-label="ضبط ویس">
          <button className="icon-btn" onClick={cancelRec} aria-label="لغو ضبط"><IconTrash /></button>
          <span className="tg-dot" aria-hidden="true" />
          <span className="grow num" role="timer">{mm(rec.seconds)}</span>
          <button className="tg-send" onClick={finishRecording} aria-label="ارسال ویس"><IconSend /></button>
        </div>
      ) : (
        <div className="tg-compose">
          {editIdx !== null && (
            <div className="tg-editing" role="status">
              <IconEdit style={{ width: 18, height: 18 }} />
              <span className="grow">ویرایش پیام {faNum(editIdx + 1)}</span>
              <button className="icon-btn" onClick={resetComposer} aria-label="لغو ویرایش"><IconClose /></button>
            </div>
          )}
          {btns.length > 0 && (
            <div className="tg-btns" aria-label="دکمه‌های پیام">
              {btns.map((b, k) => (
                <span key={k} className="chip tg-chip">
                  <button type="button" className="tg-chip-main" onClick={() => setBtnSheet({ index: k, draft: b, err: '' })} aria-label={`ویرایش دکمه ${b.title}`}>
                    {b.kind === 'link' ? <IconLink style={{ width: 15, height: 15 }} /> : <IconSend style={{ width: 15, height: 15 }} />}{b.title}
                  </button>
                  <button className="chip-x" aria-label={`حذف دکمه ${b.title}`} onClick={() => setBtns(btns.filter((_, j) => j !== k))}><IconClose /></button>
                </span>
              ))}
            </div>
          )}
          <div className="tg-bar">
            {editIdx === null && <button className="icon-btn" onClick={() => setAttachOpen(true)} aria-label="افزودن عکس، ویدیو یا ویترین" disabled={full}><IconAttach /></button>}
            <button className="icon-btn" onClick={() => setBtnSheet({ index: null, draft: emptyBtn(), err: '' })} aria-label="افزودن دکمه زیر پیام" disabled={btns.length >= MAX_BUTTONS}><IconLink /></button>
            <textarea ref={inputRef} className="tg-input" rows={1} placeholder="پیام…" value={text} aria-label="متن پیام"
              onChange={(e) => setText(e.target.value)} />
            {text.trim()
              ? <button className="tg-send" onClick={sendText} aria-label={editIdx !== null ? 'ذخیرهٔ ویرایش' : 'افزودن پیام'}>{editIdx !== null ? <IconCheck /> : <IconSend />}</button>
              : <button className="tg-send tg-mic" onClick={startRec} aria-label="ضبط ویس" disabled={full || editIdx !== null || btns.length > 0}><IconMic /></button>}
          </div>
        </div>
      )}

      <input ref={imgIn} type="file" accept="image/png,image/jpeg" hidden onChange={(e) => { const f = e.target.files?.[0]; e.target.value = ''; if (f) void upload(f, 'image'); else replaceIdx.current = null; }} />
      <input ref={vidIn} type="file" accept="video/mp4,video/quicktime,video/webm,video/ogg" hidden onChange={(e) => { const f = e.target.files?.[0]; e.target.value = ''; if (f) void upload(f, 'video'); else replaceIdx.current = null; }} />

      <Sheet open={attachOpen} onClose={() => setAttachOpen(false)} title="افزودن">
        <div className="attach-grid">
          <button onClick={() => { setAttachOpen(false); imgIn.current?.click(); }}><span className="item-ico"><IconImage /></span>عکس</button>
          <button onClick={() => { setAttachOpen(false); vidIn.current?.click(); }}><span className="item-ico"><IconVideo /></span>ویدیو</button>
          <button onClick={() => { setAttachOpen(false); setShowcase({ index: null, initial: null }); }}><span className="item-ico"><IconShowcase /></span>ویترین</button>
        </div>
        <p className="hint">عکس تا ۸ مگابایت (PNG یا JPEG) و ویدیو تا ۲۵ مگابایت. فایل‌ها روی سرور خودمان ذخیره می‌شوند؛ لینک بیرونی قبول نمی‌شود.</p>
      </Sheet>

      <Sheet open={menu !== null} onClose={() => setMenu(null)} title={menu !== null ? `پیام ${faNum(menu + 1)}` : ''}>
        <div className="menu-list">
          {editable && <button className="menu-item" onClick={startEdit}><IconEdit /> <span className="grow">{cur?.messageType === 'Image' || cur?.messageType === 'Video' ? 'جایگزین کردن فایل' : 'ویرایش'}</span></button>}
          <button className="menu-item" onClick={() => move(-1)} disabled={menu === 0}><IconUp /> <span className="grow">بردن به بالا (زودتر ارسال شود)</span></button>
          <button className="menu-item" onClick={() => move(1)} disabled={menu === value.length - 1}><IconDown /> <span className="grow">بردن به پایین (دیرتر ارسال شود)</span></button>
          <button className="menu-item danger" onClick={() => { if (menu !== null) removeAt(menu); setMenu(null); }}><IconTrash /> <span className="grow">حذف</span></button>
        </div>
      </Sheet>

      <Sheet open={!!btnSheet} onClose={() => setBtnSheet(null)} title={btnSheet?.index === null ? 'دکمهٔ جدید زیر پیام' : 'ویرایش دکمه'}
        footer={<button className="btn btn-primary btn-block" onClick={saveBtn}>{btnSheet?.index === null ? 'افزودن دکمه' : 'ذخیره'}</button>}>
        {btnSheet && (
          <>
            <div className="seg" role="radiogroup" aria-label="نوع دکمه">
              <button role="radio" aria-checked={btnSheet.draft.kind === 'link'} className={btnSheet.draft.kind === 'link' ? 'on' : ''} onClick={() => setBtnSheet({ ...btnSheet, draft: { ...btnSheet.draft, kind: 'link', value: '' }, err: '' })}><IconLink /> لینک</button>
              <button role="radio" aria-checked={btnSheet.draft.kind === 'text'} className={btnSheet.draft.kind === 'text' ? 'on' : ''} onClick={() => setBtnSheet({ ...btnSheet, draft: { ...btnSheet.draft, kind: 'text', value: '' }, err: '' })}><IconSend /> متن ساده</button>
            </div>
            <div className="field">
              <label htmlFor="bt">عنوان دکمه</label>
              <input id="bt" className="input" maxLength={MAX_BUTTON_TITLE} value={btnSheet.draft.title} placeholder="مثلاً: قیمت‌ها"
                onChange={(e) => setBtnSheet({ ...btnSheet, draft: { ...btnSheet.draft, title: e.target.value }, err: '' })} />
            </div>
            {btnSheet.draft.kind === 'link' ? (
              <div className="field">
                <label htmlFor="bv">لینک</label>
                <input id="bv" className="input ltr" inputMode="url" placeholder="https://…" value={btnSheet.draft.value}
                  onChange={(e) => setBtnSheet({ ...btnSheet, draft: { ...btnSheet.draft, value: e.target.value }, err: '' })} />
                <p className="hint">با زدن این دکمه، مشتری وارد لینک می‌شود.</p>
              </div>
            ) : (
              <div className="notice" style={{ display: 'block' }}>
                برای این دکمه باید یک پاسخ جدا بسازی: یک «پاسخ دایرکت» با کلمهٔ کلیدی <b>{btnSheet.draft.title.trim() || 'عنوان دکمه'}</b> (دقیقاً همین عنوان).
                وقتی مشتری روی دکمه بزند، همان پاسخ برایش ارسال می‌شود.
              </div>
            )}
            {btnSheet.err && <p className="field-err" role="alert">{btnSheet.err}</p>}
          </>
        )}
      </Sheet>

      <ShowcaseEditor open={!!showcase} initial={showcase?.initial ?? null} onClose={() => setShowcase(null)}
        onSave={(s) => { if (showcase) put(showcaseMessage(s), showcase.index); setShowcase(null); }} />
    </div>
  );
}
