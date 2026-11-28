'use client';

import { useEffect, useRef, useState } from 'react';
import { errorText, uploadFile } from '@/lib/api';
import { faNum } from '@/lib/format';
import { MAX_BUTTON_TITLE } from '@/lib/keyword';
import { isHttps, MAX_CARD_BUTTONS, MAX_SHOWCASE_CARDS } from '@/lib/messages';
import type { ShowcaseCard, ShowcaseContent } from '@/lib/types';
import { IconImage, IconPlus, IconTrash } from './icons';
import { Sheet } from './ui';

const emptyCard = (): ShowcaseCard => ({ title: '', subtitle: '', imageUrl: '', buttons: [] });

// A showcase = a swipeable row of cards. Each card: picture (uploaded), title, description and up to 3 link buttons.
export default function ShowcaseEditor({ open, initial, onSave, onClose }: {
  open: boolean; initial: ShowcaseContent | null; onSave: (s: ShowcaseContent) => void; onClose: () => void;
}) {
  const [cards, setCards] = useState<ShowcaseCard[]>([emptyCard()]);
  const [errs, setErrs] = useState<string[]>([]);
  const [busy, setBusy] = useState<number | null>(null);
  const file = useRef<HTMLInputElement>(null);
  const target = useRef(0);

  useEffect(() => {
    if (open) { setCards(initial?.elements.length ? initial.elements.map((c) => ({ ...c, subtitle: c.subtitle ?? '', buttons: c.buttons ?? [] })) : [emptyCard()]); setErrs([]); }
  }, [open, initial]);

  const upd = (i: number, p: Partial<ShowcaseCard>) => setCards((x) => x.map((c, k) => (k === i ? { ...c, ...p } : c)));

  async function pick(f: File | undefined) {
    if (!f) return;
    const i = target.current;
    setBusy(i);
    let warn = '';
    try { upd(i, { imageUrl: await uploadFile(f, 'image', undefined, (w) => { warn = w; }) }); setErrs(warn ? [warn] : []); }
    catch (e) { setErrs([errorText(e)]); }
    finally { setBusy(null); if (file.current) file.current.value = ''; }
  }

  function save() {
    const e: string[] = [];
    cards.forEach((c, i) => {
      const p = `کارت ${faNum(i + 1)}: `;
      if (!c.title.trim()) e.push(p + 'عنوان را بنویس.');
      if (!c.imageUrl) e.push(p + 'یک عکس انتخاب کن.');
      c.buttons.forEach((b, k) => {
        if (!b.title.trim() || b.title.length > MAX_BUTTON_TITLE) e.push(`${p}عنوان دکمهٔ ${faNum(k + 1)} باید ۱ تا ${faNum(MAX_BUTTON_TITLE)} حرف باشد.`);
        if (!isHttps(b.url)) e.push(`${p}لینک دکمهٔ ${faNum(k + 1)} باید با https شروع شود.`);
      });
    });
    setErrs(e);
    if (e.length) return;
    onSave({ elements: cards.map((c) => ({ title: c.title.trim(), subtitle: c.subtitle.trim(), imageUrl: c.imageUrl, buttons: c.buttons.map((b) => ({ type: 'web_url', title: b.title.trim(), url: b.url.trim() })) })) });
  }

  return (
    <Sheet open={open} onClose={onClose} title="ویترین"
      footer={<button className="btn btn-primary btn-block" onClick={save} disabled={busy !== null}>ذخیرهٔ ویترین</button>}>
      <p className="muted small">ویترین چند کارت است که مشتری با کشیدن به چپ و راست می‌بیند. هر کارت عکس، عنوان، توضیح و دکمهٔ لینک دارد.</p>
      <input ref={file} type="file" accept="image/png,image/jpeg" hidden onChange={(e) => pick(e.target.files?.[0])} />
      {cards.map((c, i) => (
        <section key={i} className="card" style={{ boxShadow: 'none', border: '1.5px solid var(--line)' }}>
          <div className="row" style={{ justifyContent: 'space-between', marginBottom: 10 }}>
            <b>کارت {faNum(i + 1)}</b>
            {cards.length > 1 && <button className="icon-btn" aria-label="حذف کارت" onClick={() => setCards((x) => x.filter((_, k) => k !== i))}><IconTrash /></button>}
          </div>
          <div className="stack">
            <button type="button" className="pick-img" onClick={() => { target.current = i; file.current?.click(); }} disabled={busy !== null}>
              {/* eslint-disable-next-line @next/next/no-img-element */}
              {c.imageUrl ? <img src={c.imageUrl} alt="" /> : <span><IconImage /> {busy === i ? 'در حال آپلود…' : 'انتخاب عکس'}</span>}
            </button>
            <div className="field"><label>عنوان</label><input className="input" value={c.title} maxLength={80} onChange={(e) => upd(i, { title: e.target.value })} /></div>
            <div className="field"><label>توضیح (اختیاری)</label><input className="input" value={c.subtitle} maxLength={80} onChange={(e) => upd(i, { subtitle: e.target.value })} /></div>
            {c.buttons.map((b, k) => (
              <div key={k} className="stack" style={{ gap: 8 }}>
                <div className="row">
                  <input className="input grow" placeholder="عنوان دکمه" value={b.title} maxLength={MAX_BUTTON_TITLE}
                    onChange={(e) => upd(i, { buttons: c.buttons.map((x, j) => (j === k ? { ...x, title: e.target.value } : x)) })} />
                  <button className="icon-btn" aria-label="حذف دکمه" onClick={() => upd(i, { buttons: c.buttons.filter((_, j) => j !== k) })}><IconTrash /></button>
                </div>
                <input className="input ltr" placeholder="https://…" inputMode="url" value={b.url}
                  onChange={(e) => upd(i, { buttons: c.buttons.map((x, j) => (j === k ? { ...x, url: e.target.value } : x)) })} />
              </div>
            ))}
            {c.buttons.length < MAX_CARD_BUTTONS && (
              <button className="btn btn-ghost btn-sm" onClick={() => upd(i, { buttons: [...c.buttons, { type: 'web_url', title: '', url: '' }] })}><IconPlus style={{ width: 18, height: 18 }} /> دکمهٔ لینک</button>
            )}
          </div>
        </section>
      ))}
      {cards.length < MAX_SHOWCASE_CARDS && (
        <button className="btn btn-ghost" onClick={() => setCards((x) => [...x, emptyCard()])}><IconPlus style={{ width: 20, height: 20 }} /> کارت جدید</button>
      )}
      {errs.length > 0 && <div className="notice notice-err" role="alert" style={{ display: 'block' }}><ul>{errs.map((m, i) => <li key={i}>{m}</li>)}</ul></div>}
    </Sheet>
  );
}
