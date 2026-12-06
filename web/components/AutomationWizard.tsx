'use client';

import Link from 'next/link';
import { useEffect, useMemo, useRef, useState } from 'react';
import { useRouter } from 'next/navigation';
import { api, ApiError, errorText } from '@/lib/api';
import { useAccount } from '@/lib/account';
import { useAuth } from '@/lib/auth';
import { faNum } from '@/lib/format';
import { MAX_BUTTON_TITLE, MAX_KEYWORDS, MAX_KEYWORD_LEN, MAX_TEXT, normalize } from '@/lib/keyword';
import { previewText } from '@/lib/messages';
import type {
  Automation, AutomationDto, CommentScope, DmScope, KeywordConflict, MatchType, ReplyChannel, ResponseDto, TriggerType,
} from '@/lib/types';
import ChatPreview from './ChatPreview';
import ConflictSheet, { OverlapSheet } from './ConflictSheet';
import { IconBack, IconBulb, IconCheck, IconClose, IconComment, IconDm, IconPlus, IconTrash, Logo } from './icons';
import MessageBuilder from './MessageBuilder';
import PostPicker from './PostPicker';
import { ConfirmSheet, Notice, Spinner, Switch } from './ui';

type StepId = 'scope' | 'posts' | 'keywords' | 'channel' | 'follow' | 'replies' | 'review';

interface Draft {
  accountId: string;
  trigger: TriggerType;
  dmScope: DmScope;
  commentScope: CommentScope;
  postIds: string[];
  matchAll: boolean;
  mode: 'keywords' | 'all' | null;      // null until the user picks (nothing is preselected)
  keywords: string[];
  matchType: MatchType;
  channel: ReplyChannel;
  publicReply: string;
  variants: string[];                // extra public reply texts (random pick) so replies don't look copy-pasted
  requireFollow: boolean;
  followText: string;
  followButton: string;
  responses: ResponseDto[];
  priority: number;
  isActive: boolean;
}

export const DEFAULT_FOLLOW_TEXT = 'برای دریافت این پیام ابتدا پیج را دنبال کنید، سپس روی دکمهٔ زیر بزنید 🙏';
export const DEFAULT_FOLLOW_BUTTON = 'دنبال کردم ✅';
const EMOJIS = ['🙏', '❤️', '😍', '🌹', '👌', '🔥', '✅', '😊', '🎁', '📩', '👇', '✨'];

const wantsDm = (d: Draft) => d.trigger === 'Dm' || d.channel !== 'Comment';
const wantsPublic = (d: Draft) => d.trigger === 'Comment' && d.channel !== 'Dm';

function initial(trigger: TriggerType, accountId: string): Draft {
  return {
    accountId, trigger, dmScope: 'AllMessages', commentScope: 'AllPosts', postIds: [], matchAll: false, mode: null, keywords: [], matchType: 'Contains',
    channel: 'Dm', publicReply: '', variants: [], requireFollow: false, followText: DEFAULT_FOLLOW_TEXT, followButton: DEFAULT_FOLLOW_BUTTON,
    responses: [], priority: 0, isActive: true,
  };
}

function Ask({ title, sub }: { title: string; sub?: string }) {
  return (
    <div className="wz-ask">
      <Logo size={38} />
      <div className="wz-q"><h2>{title}</h2>{sub && <p className="muted">{sub}</p>}</div>
    </div>
  );
}
function Tip({ title, children }: { title: string; children: React.ReactNode }) {
  return <div className="tip"><IconBulb /><div><b>{title}</b>{children}</div></div>;
}

export default function AutomationWizard({ id, type }: { id?: string; type?: TriggerType }) {
  const router = useRouter();
  const { canEdit, ready } = useAuth();
  const { accounts, selected, loading: accLoading } = useAccount();
  const editing = !!id;

  const [d, setD] = useState<Draft | null>(null);
  const [loadErr, setLoadErr] = useState('');
  const [step, setStep] = useState<StepId>('scope');
  const [touched, setTouched] = useState(false);
  const [kwInput, setKwInput] = useState('');
  const [kwErr, setKwErr] = useState('');
  const [leaveAsk, setLeaveAsk] = useState(false);
  const [saving, setSaving] = useState(false);
  const [saveErrs, setSaveErrs] = useState<string[]>([]);
  const [limitHit, setLimitHit] = useState(false);
  const [done, setDone] = useState<string[] | null>(null);
  const [overlap, setOverlap] = useState<{ list: KeywordConflict[]; word: string } | null>(null);
  const [conflict, setConflict] = useState<{ list: KeywordConflict[]; apply: () => void; cancel: () => void } | null>(null);
  const [resolving, setResolving] = useState(false);
  const scrollRef = useRef<HTMLDivElement>(null);

  const listHref = (d?.trigger ?? type) === 'Comment' ? '/dashboard/comments' : '/dashboard/dm';
  const upd = (p: Partial<Draft>) => { setD((x) => (x ? { ...x, ...p } : x)); setTouched(true); };

  /* ---- load ---- */
  useEffect(() => {
    if (!ready || accLoading) return;
    let alive = true;
    (async () => {
      try {
        if (id) {
          const a = await api<Automation>(`/api/automations/${id}`);
          if (!alive) return;
          const legacyGate = a.responses.some((r) => r.requireFollow);
          setD({
            accountId: a.accountId, trigger: a.triggerType, dmScope: a.dmScope, commentScope: a.commentScope, postIds: a.postIds ?? [],
            matchAll: a.matchAll, mode: a.matchAll ? 'all' : 'keywords', keywords: a.keywords.split(',').filter(Boolean), matchType: a.matchType,
            channel: (a.replyChannel as string).includes(',') ? 'Comment, Dm' : a.replyChannel, publicReply: a.publicReplyText ?? '', variants: a.publicReplyVariants ?? [],
            requireFollow: a.requireFollow || legacyGate, followText: a.followNoticeText ?? DEFAULT_FOLLOW_TEXT, followButton: a.followButtonText ?? DEFAULT_FOLLOW_BUTTON,
            responses: a.responses.map((r) => ({ ...r, requireFollow: false })), priority: a.priority, isActive: a.isActive,
          });
        } else if (selected) {
          setD(initial(type ?? 'Dm', selected.id));
        }
      } catch (e) { if (alive) setLoadErr(errorText(e)); }
    })();
    return () => { alive = false; };
  }, [id, type, ready, accLoading, selected?.id]); // eslint-disable-line react-hooks/exhaustive-deps

  /* ---- steps (depend on choices) ---- */
  const steps: StepId[] = useMemo(() => {
    if (!d) return ['scope'];
    const s: StepId[] = ['scope'];
    if (d.trigger === 'Comment' && d.commentScope === 'SpecificPosts') s.push('posts');
    s.push('keywords');
    if (d.trigger === 'Comment') s.push('channel');
    if (wantsDm(d)) s.push('follow', 'replies');
    s.push('review');
    return s;
  }, [d]);
  const idx = Math.max(0, steps.indexOf(step));
  const cur = steps[idx];

  useEffect(() => { scrollRef.current?.scrollTo({ top: 0 }); }, [cur]);

  // After saving: show the success message for 5 seconds, then go to the list.
  useEffect(() => {
    if (!done) return;
    const t = setTimeout(() => router.replace(listHref), 5000);
    return () => clearTimeout(t);
  }, [done]); // eslint-disable-line react-hooks/exhaustive-deps
  useEffect(() => {
    if (!touched || done) return;
    const h = (e: BeforeUnloadEvent) => { e.preventDefault(); };
    window.addEventListener('beforeunload', h);
    return () => window.removeEventListener('beforeunload', h);
  }, [touched, done]);

  /* ---- dto + conflicts ---- */
  function toDto(x: Draft, keywords = x.keywords, matchAll = x.matchAll): AutomationDto {
    const dm = wantsDm(x);
    return {
      accountId: x.accountId, triggerType: x.trigger, keywords: keywords.join(','), matchType: x.matchType, priority: x.priority,
      followUpAfterHours: null, followUpText: null, isActive: x.isActive,
      responses: dm ? x.responses : [],
      dmScope: x.dmScope, commentScope: x.commentScope, postIds: x.commentScope === 'SpecificPosts' ? x.postIds : [],
      matchAll, replyChannel: x.trigger === 'Comment' ? x.channel : 'Dm',
      publicReplyText: wantsPublic(x) ? x.publicReply.trim() : null,
      publicReplyVariants: wantsPublic(x) ? x.variants.map((v) => v.trim()).filter(Boolean) : [],
      requireFollow: dm && x.requireFollow,
      followNoticeText: dm && x.requireFollow ? x.followText.trim() : null,
      followButtonText: dm && x.requireFollow ? x.followButton.trim() : null,
    };
  }

  async function findConflicts(keywords: string[], matchAll: boolean): Promise<{ conflicts: KeywordConflict[]; overlaps: KeywordConflict[] }> {
    if (!d) return { conflicts: [], overlaps: [] };
    try {
      const r = await api<{ conflicts: KeywordConflict[]; overlaps: KeywordConflict[] }>(`/api/automations/conflicts${id ? `?id=${id}` : ''}`, { method: 'POST', body: toDto(d, keywords, matchAll) });
      return { conflicts: r.conflicts ?? [], overlaps: r.overlaps ?? [] };
    } catch { return { conflicts: [], overlaps: [] }; }          // the final save re-checks on the server anyway
  }

  async function deleteOld(list: KeywordConflict[]) {
    const ids = [...new Set(list.map((c) => c.automationId))];
    for (const x of ids) await api(`/api/automations/${x}`, { method: 'DELETE' });
  }

  async function resolveConflict() {
    if (!conflict) return;
    setResolving(true);
    try { await deleteOld(conflict.list); const a = conflict.apply; setConflict(null); a(); }
    catch (e) { setKwErr(errorText(e)); setConflict(null); }
    finally { setResolving(false); }
  }

  /* ---- keywords ---- */
  async function commitKeywords(raw: string) {
    if (!d) return;
    const parts = raw.split(/[,،\n]/).map((x) => x.trim()).filter(Boolean);
    let err = '';
    const fresh: string[] = [];
    for (const p of parts) {
      if (p.length > MAX_KEYWORD_LEN) { err = `هر کلمه حداکثر ${faNum(MAX_KEYWORD_LEN)} حرف باشد.`; continue; }
      if (d.keywords.some((k) => normalize(k) === normalize(p)) || fresh.some((k) => normalize(k) === normalize(p))) continue;
      if (d.keywords.length + fresh.length >= MAX_KEYWORDS) { err = `حداکثر ${faNum(MAX_KEYWORDS)} کلمه می‌توانی اضافه کنی.`; break; }
      fresh.push(p);
    }
    setKwErr(err); setKwInput('');
    if (fresh.length === 0) return;
    const { conflicts, overlaps } = await findConflicts(fresh, false);
    const apply = () => { upd({ keywords: [...d.keywords, ...fresh] }); if (overlaps.length) setOverlap({ list: overlaps, word: fresh[0] }); };
    if (conflicts.length === 0) apply();
    else setConflict({ list: conflicts, apply, cancel: () => undefined });
  }

  async function setMatchAll(v: boolean) {
    if (!d) return;
    upd({ matchAll: v, mode: v ? 'all' : 'keywords' });
    if (!v) return;
    // "any message" never needs a decision: just tell the user which existing automation will also answer.
    const { overlaps } = await findConflicts([], true);
    if (overlaps.length) setOverlap({ list: overlaps, word: '' });
  }

  /* ---- navigation ---- */
  const canNext = (() => {
    if (!d) return false;
    switch (cur) {
      case 'posts': return d.postIds.length > 0;
      case 'keywords': return d.mode === 'all' || (d.mode === 'keywords' && (d.keywords.length > 0 || kwInput.trim().length > 0));
      case 'channel': return d.channel === 'Dm' || d.publicReply.trim().length > 0;
      case 'follow': return !d.requireFollow || (d.followText.trim().length > 0 && d.followButton.trim().length > 0);
      case 'replies': return d.responses.length > 0;
      default: return true;
    }
  })();

  async function next() {
    if (cur === 'keywords' && kwInput.trim()) { await commitKeywords(kwInput); return; }
    setStep(steps[Math.min(idx + 1, steps.length - 1)]);
  }
  function back() {
    if (idx > 0) { setStep(steps[idx - 1]); return; }
    if (touched) setLeaveAsk(true); else router.push(listHref);
  }

  /* ---- save ---- */
  async function save(force = false) {
    if (!d) return;
    setSaving(true); setSaveErrs([]); setLimitHit(false);
    try {
      const r = await api<{ warnings?: string[] }>(editing ? `/api/automations/${id}` : '/api/automations', { method: editing ? 'PUT' : 'POST', body: toDto(d) });
      setTouched(false); setDone(r.warnings ?? []);
    } catch (e) {
      if (e instanceof ApiError) {
        if (e.status === 409 && !force) {
          const list = (e.data as { conflicts?: KeywordConflict[] } | null)?.conflicts;
          if (list?.length) { setConflict({ list, apply: () => void save(true), cancel: () => undefined }); return; }
        }
        setSaveErrs(e.errors.length ? e.errors : [e.message]);
        { const code = (e.data as { code?: string } | null)?.code; if (code === 'plan_limit' || code === 'feature_locked') setLimitHit(true); }
      } else setSaveErrs([errorText(e)]);
    } finally { setSaving(false); }
  }

  /* ---- guards ---- */
  if (ready && !canEdit) {
    return <div className="auth"><Notice kind="warn">نقش «بیننده» اجازهٔ ساخت یا ویرایش اتوماسیون را ندارد.</Notice><Link href={listHref} className="btn btn-primary">بازگشت</Link></div>;
  }
  if (loadErr) return <div className="auth"><Notice kind="err">{loadErr}</Notice><Link href="/dashboard" className="btn btn-primary">بازگشت</Link></div>;
  if (!accLoading && accounts.length === 0) {
    return (
      <div className="auth">
        <h1>اول پیج را وصل کن</h1>
        <p className="muted">اتوماسیون روی یک پیج اینستاگرام کار می‌کند. وصل کردنش یک دقیقه طول می‌کشد.</p>
        <Link href="/dashboard/accounts" className="btn btn-primary">وصل کردن پیج</Link>
        <Link href="/dashboard" className="btn btn-ghost">بعداً</Link>
      </div>
    );
  }
  if (!d) return <div style={{ minHeight: '100dvh', display: 'grid', placeItems: 'center' }}><Spinner /></div>;

  /* ---- finished ---- */
  if (done) {
    return (
      <div className="wz"><div className="wz-scroll"><div className="wz-inner done-screen">
        <div className="done-check"><IconCheck /></div>
        <h1>{editing ? 'تغییرات با موفقیت ذخیره شد' : 'عملیات با موفقیت ثبت شد'}</h1>
        {done.map((w, i) => <Notice key={i} kind="warn">{w}</Notice>)}
      </div></div></div>
    );
  }

  const isLast = cur === 'review';
  const acc = accounts.find((a) => a.id === d.accountId);
  const noun = d.trigger === 'Comment' ? 'کامنت' : 'پیام';

  return (
    <div className="wz">
      <div className="wz-top">
        <div className="wz-bar">
          <button className="icon-btn" onClick={back} aria-label={idx === 0 ? 'خروج' : 'مرحلهٔ قبل'}>{idx === 0 ? <IconClose /> : <IconBack />}</button>
          <div className="wz-steps" role="progressbar" aria-valuemin={1} aria-valuemax={steps.length} aria-valuenow={idx + 1} aria-label="پیشرفت">
            {steps.map((s, i) => <i key={s} className={i <= idx ? 'done' : ''} />)}
          </div>
          <span className="wz-count num">{faNum(idx + 1)} از {faNum(steps.length)}</span>
        </div>
      </div>

      <div className={`wz-scroll ${cur === 'replies' ? 'fill' : ''}`} ref={scrollRef}>
        <div className={`wz-inner ${cur === 'replies' ? 'fill' : ''}`} key={cur}>

          {cur === 'scope' && d.trigger === 'Dm' && (
            <>
              <Ask title="به کدام پیام‌ها جواب بدهیم؟" sub="مشخص کن اتوماسیون روی چه پیام‌هایی در دایرکت کار کند." />
              <div role="radiogroup" aria-label="محدوده" className="stack">
                <button role="radio" aria-checked={d.dmScope === 'AllMessages'} className="choice" onClick={() => upd({ dmScope: 'AllMessages' })}>
                  <span className="item-ico"><IconDm /></span>
                  <span><b>هر پیامی که در دایرکت می‌آید</b><span className="muted">هر کسی در دایرکت پیج پیام بدهد، بررسی می‌شود.</span></span>
                </button>
                <button role="radio" aria-checked={d.dmScope === 'StoryReplyOnly'} className="choice" onClick={() => upd({ dmScope: 'StoryReplyOnly' })}>
                  <span className="item-ico"><IconComment /></span>
                  <span><b>فقط ریپلای روی استوری</b><span className="muted">فقط وقتی کسی به استوری پیجت جواب می‌دهد (ریکشن ایموجی هم حساب می‌شود).</span></span>
                </button>
              </div>
            </>
          )}

          {cur === 'scope' && d.trigger === 'Comment' && (
            <>
              <Ask title="روی کدام کامنت‌ها اعمال شود؟" sub="این تنظیم روی کدام پست‌ها کار کند؟" />
              <div role="radiogroup" aria-label="محدوده" className="stack">
                <button role="radio" aria-checked={d.commentScope === 'AllPosts'} className="choice" onClick={() => upd({ commentScope: 'AllPosts' })}>
                  <span className="item-ico"><IconComment /></span>
                  <span><b>روی همهٔ پست‌ها</b><span className="muted">پست‌ها و ریل‌های فعلی و آینده.</span></span>
                </button>
                <button role="radio" aria-checked={d.commentScope === 'SpecificPosts'} className="choice" onClick={() => upd({ commentScope: 'SpecificPosts' })}>
                  <span className="item-ico"><IconCheck /></span>
                  <span><b>فقط پست‌های خاص</b><span className="muted">در مرحلهٔ بعد پست‌ها را با عکسشان انتخاب می‌کنی.</span></span>
                </button>
                <button role="radio" aria-checked={d.commentScope === 'Live'} className="choice" onClick={() => upd({ commentScope: 'Live' })}>
                  <span className="item-ico"><IconDm /></span>
                  <span><b>کامنت‌های لایو</b><span className="muted">وقتی پیجت لایو است و کسی کامنت می‌گذارد.</span></span>
                </button>
              </div>
            </>
          )}

          {cur === 'posts' && (
            <>
              <Ask title="روی کدام پست‌ها؟" sub="هر چند پست که می‌خواهی انتخاب کن." />
              <PostPicker accountId={d.accountId} value={d.postIds} onChange={(v) => upd({ postIds: v })} />
            </>
          )}

          {cur === 'keywords' && (
            <>
              <Ask title={d.trigger === 'Comment' ? 'به چه کامنت‌هایی جواب بدهیم؟' : 'به چه پیام‌هایی جواب بدهیم؟'}
                sub="یا فقط وقتی کلمهٔ مشخصی بگویند، یا به همه." />
              <div role="radiogroup" aria-label="نوع شرط" className="stack" style={{ gap: 10 }}>
                <button role="radio" aria-checked={d.mode === 'keywords'} className="choice" onClick={() => void setMatchAll(false)}>
                  <span className="item-ico"><IconCheck /></span>
                  <span><b>ارسال پیام با کلمات کلیدی</b><span className="muted">فقط وقتی مشتری یکی از کلمه‌هایی که تعیین می‌کنی را بنویسد.</span></span>
                </button>
                <button role="radio" aria-checked={d.mode === 'all'} className="choice" onClick={() => void setMatchAll(true)}>
                  <span className="item-ico"><IconCheck /></span>
                  <span><b>ارسال پیام با هر {noun}ی که می‌آید</b><span className="muted">به همهٔ {noun}‌ها، بدون نیاز به کلمهٔ خاص.</span></span>
                </button>
              </div>
              {d.mode !== 'keywords' ? (
                null
              ) : (
                <>
                  <div className="field">
                    <label htmlFor="kw">کلمهٔ کلیدی</label>
                    <div className="row">
                      <input id="kw" className="input grow" value={kwInput} placeholder="مثلاً: آدرس" enterKeyHint="done"
                        onChange={(e) => { setKwInput(e.target.value); setKwErr(''); }}
                        onKeyDown={(e) => { if (e.key === 'Enter') { e.preventDefault(); void commitKeywords(kwInput); } }} />
                      <button className="btn btn-primary" style={{ minWidth: 64, padding: 0 }} onClick={() => void commitKeywords(kwInput)} disabled={!kwInput.trim()} aria-label="افزودن کلمه"><IconPlus /></button>
                    </div>
                    {kwErr && <p className="field-err" role="alert">{kwErr}</p>}
                    <div className="counter">{faNum(d.keywords.length)} از {faNum(MAX_KEYWORDS)}</div>
                  </div>
                  {d.keywords.length > 0 && (
                    <div className="chips" aria-label="کلمات اضافه‌شده">
                      {d.keywords.map((k) => (
                        <span key={k} className="chip">{k}
                          <button className="chip-x" aria-label={`حذف ${k}`} onClick={() => upd({ keywords: d.keywords.filter((x) => x !== k) })}><IconClose /></button>
                        </span>
                      ))}
                    </div>
                  )}
                  <Tip title="چند کلمه بگذار">
                    مشتری‌ها یک چیز را به چند شکل می‌گویند. هر شکل را جدا اضافه کن. فرق «ی/ي»، «ک/ك» و اعداد فارسی و انگلیسی را خودمان حساب می‌کنیم.
                  </Tip>
                </>
              )}
            </>
          )}

          {cur === 'channel' && (
            <>
              <Ask title="جواب کجا فرستاده شود؟" sub="زیر خود کامنت، در دایرکت، یا هر دو." />
              <div role="radiogroup" aria-label="محل پاسخ" className="stack">
                <button role="radio" aria-checked={d.channel === 'Comment'} className="choice" onClick={() => upd({ channel: 'Comment' })}>
                  <span className="item-ico"><IconComment /></span>
                  <span><b>فقط زیر کامنت</b><span className="muted">یک جواب کوتاه عمومی زیر همان کامنت.</span></span>
                </button>
                <button role="radio" aria-checked={d.channel === 'Dm'} className="choice" onClick={() => upd({ channel: 'Dm' })}>
                  <span className="item-ico"><IconDm /></span>
                  <span><b>فقط در دایرکت</b><span className="muted">پیام خصوصی برای کسی که کامنت گذاشته.</span></span>
                </button>
                <button role="radio" aria-checked={d.channel === 'Comment, Dm'} className="choice" onClick={() => upd({ channel: 'Comment, Dm' })}>
                  <span className="item-ico"><IconCheck /></span>
                  <span><b>هر دو <span className="badge badge-brand">پیشنهادی</span></b><span className="muted">زیر کامنت می‌نویسیم «در دایرکت فرستادیم» و جواب اصلی را در دایرکت می‌فرستیم.</span></span>
                </button>
              </div>
              {d.channel !== 'Dm' && (
                <div className="field">
                  <label htmlFor="pub">متن جواب زیر کامنت</label>
                  <textarea id="pub" className="textarea" style={{ minHeight: 96 }} maxLength={500} placeholder="مثلاً: ممنون! جواب را در دایرکت فرستادیم 🙏"
                    value={d.publicReply} onChange={(e) => upd({ publicReply: e.target.value })} />
                  <div className="chips" aria-label="ایموجی">
                    {EMOJIS.map((e) => <button key={e} type="button" className="chip chip-btn" aria-label={`افزودن ${e}`} onClick={() => upd({ publicReply: d.publicReply + e })}>{e}</button>)}
                  </div>
                  <p className="hint">زیر کامنت فقط یک جواب متنی (با ایموجی) ممکن است؛ عکس، ویدیو و دکمه نمی‌شود.</p>

                  {d.variants.map((v, i) => (
                    <div key={i} className="variant-row">
                      <textarea className="textarea" style={{ minHeight: 72 }} maxLength={500} aria-label={`متن جایگزین ${i + 1}`} placeholder="یک نسخهٔ دیگر از همین جواب…"
                        value={v} onChange={(e) => upd({ variants: d.variants.map((x, j) => (j === i ? e.target.value : x)) })} />
                      <button type="button" className="icon-btn" aria-label={`حذف متن جایگزین ${i + 1}`} onClick={() => upd({ variants: d.variants.filter((_, j) => j !== i) })}><IconTrash /></button>
                    </div>
                  ))}
                  {d.variants.length < 4 && (
                    <button type="button" className="btn btn-ghost btn-sm" onClick={() => upd({ variants: [...d.variants, ''] })}><IconPlus style={{ width: 18, height: 18 }} /> افزودن متن جایگزین</button>
                  )}
                  <p className="hint">هر بار یکی از متن‌ها تصادفی انتخاب می‌شود و جواب با چند ثانیه تأخیر می‌رود. این کار از اسپم دیده شدن و محدود شدن پیج جلوگیری می‌کند.</p>
                </div>
              )}
            </>
          )}

          {cur === 'follow' && (
            <>
              <Ask title="فقط برای کسانی که فالو کرده‌اند؟" sub="اگر روشن کنی، اول بررسی می‌کنیم مشتری پیجت را فالو کرده یا نه." />
              <div className="card row" style={{ justifyContent: 'space-between' }}>
                <div className="grow"><b>فقط برای فالوورها</b><p className="muted small">کسی که فالو نکرده، اول پیام زیر را می‌گیرد.</p></div>
                <Switch checked={d.requireFollow} onChange={(v) => upd({ requireFollow: v })} label="فقط برای فالوورها" />
              </div>
              {d.requireFollow && (
                <>
                  <div className="field">
                    <label htmlFor="fn">پیامی که به فالو نکرده‌ها می‌رود</label>
                    <textarea id="fn" className="textarea" style={{ minHeight: 100 }} maxLength={MAX_TEXT} value={d.followText} onChange={(e) => upd({ followText: e.target.value })} />
                  </div>
                  <div className="field">
                    <label htmlFor="fb">متن دکمهٔ زیر پیام</label>
                    <input id="fb" className="input" maxLength={MAX_BUTTON_TITLE} value={d.followButton} onChange={(e) => upd({ followButton: e.target.value })} />
                    <p className="hint">مشتری بعد از فالو کردن روی این دکمه می‌زند.</p>
                  </div>
                  <ChatPreview trigger="Dm" sample="…" responses={[]} gate={{ text: d.followText || '…', button: d.followButton || '…' }} />
                  <Tip title="چطور کار می‌کند">
                    بعد از زدن دکمه، دوباره بررسی می‌کنیم. اگر فالو کرده باشد، پیام‌های بعدی را می‌فرستیم؛ اگر نه، همین پیام را دوباره می‌فرستیم.
                  </Tip>
                </>
              )}
            </>
          )}

          {cur === 'replies' && (
            <>
              <div className="wz-ask"><Logo size={34} /><div className="wz-q"><h2 style={{ fontSize: '1.1rem' }}>چه جوابی بفرستیم؟</h2><p className="muted small">پیام‌ها به همین ترتیب فرستاده می‌شوند. روی هر پیام بزن تا ویرایش، حذف یا جابه‌جایش کنی.</p></div></div>
              <MessageBuilder value={d.responses} onChange={(v) => upd({ responses: v })}
                firstHint={d.trigger === 'Comment' ? 'اولین پیام به‌صورت «پاسخ خصوصی به کامنت» می‌رود و فقط متن و دکمه می‌تواند باشد؛ مهم‌ترین پیام را اول بگذار.' : undefined} />
            </>
          )}

          {cur === 'review' && (
            <>
              <Ask title="همه‌چیز آماده است" sub="مشتری گفتگو را این‌طور می‌بیند." />
              <ChatPreview trigger={d.trigger} sample={d.keywords[0] || (d.matchAll ? 'هر متنی' : '')} responses={wantsDm(d) ? d.responses : []}
                publicReply={wantsPublic(d) ? d.publicReply : null}
                gate={wantsDm(d) && d.requireFollow ? { text: d.followText, button: d.followButton } : null} />
              <div className="card summary">
                {acc && accounts.length > 1 && <Row k="پیج" v={`@${acc.username}`} />}
                {d.trigger === 'Comment' && <Row k="روی" v={d.commentScope === 'AllPosts' ? 'همهٔ پست‌ها' : d.commentScope === 'Live' ? 'کامنت‌های لایو' : `${faNum(d.postIds.length)} پست انتخابی`} onEdit={() => setStep('scope')} />}
                <Row k="شرط" v={d.matchAll ? `هر ${noun}ی` : d.keywords.join('، ')} onEdit={() => setStep('keywords')} />
                {d.trigger === 'Comment' && <Row k="پاسخ در" v={d.channel === 'Comment' ? 'زیر کامنت' : d.channel === 'Dm' ? 'دایرکت' : 'زیر کامنت و دایرکت'} onEdit={() => setStep('channel')} />}
                {wantsDm(d) && <Row k="فقط فالوورها" v={d.requireFollow ? 'بله' : 'نه'} onEdit={() => setStep('follow')} />}
                {wantsDm(d) && <Row k="پیام‌ها" v={d.responses.map(previewText).slice(0, 2).join(' | ').slice(0, 60) + (d.responses.length > 2 ? '…' : '')} onEdit={() => setStep('replies')} />}
              </div>
              {saveErrs.length > 0 && (
                <div className="notice notice-err" role="alert" style={{ display: 'block' }}>
                  <ul>{saveErrs.map((m, i) => <li key={i}>{m}</li>)}</ul>
                  {limitHit && <p style={{ marginTop: 8 }}><Link href="/dashboard/billing" className="btn btn-sm btn-primary">ارتقای پلن</Link></p>}
                </div>
              )}
            </>
          )}
        </div>
      </div>

      <div className="wz-foot">
        <div className="wz-foot-in">
          <button className="btn btn-primary btn-block" disabled={!canNext || saving} onClick={isLast ? () => void save() : () => void next()}>
            {isLast ? (saving ? 'در حال ذخیره…' : editing ? 'ذخیرهٔ تغییرات' : 'ذخیره و فعال‌سازی') : 'ادامه'}
          </button>
          {cur === 'keywords' && !canNext && <p className="hint" style={{ textAlign: 'center' }}>{d.mode === null ? 'یکی از دو گزینه را انتخاب کن.' : 'حداقل یک کلمه لازم است.'}</p>}
          {cur === 'posts' && !canNext && <p className="hint" style={{ textAlign: 'center' }}>حداقل یک پست را انتخاب کن.</p>}
          {cur === 'replies' && !canNext && <p className="hint" style={{ textAlign: 'center' }}>حداقل یک پیام بساز تا ادامه بدهی.</p>}
        </div>
      </div>

      <ConflictSheet conflicts={conflict?.list ?? null} busy={resolving}
        onDeleteOld={() => void resolveConflict()}
        onGiveUp={() => { conflict?.cancel(); setConflict(null); }} />
      <OverlapSheet overlaps={overlap?.list ?? null} newKeyword={overlap?.word ?? ''} onClose={() => setOverlap(null)} />
      <ConfirmSheet open={leaveAsk} onClose={() => setLeaveAsk(false)} title="از ساخت خارج می‌شوی؟"
        text="تغییراتی که ذخیره نشده‌اند از بین می‌روند." confirmLabel="خروج" danger
        onConfirm={() => { setTouched(false); router.push(listHref); }} />
    </div>
  );
}

function Row({ k, v, onEdit }: { k: string; v: string; onEdit?: () => void }) {
  return (
    <div className="summary-row">
      <span className="muted">{k}</span>
      <span className="v">{v}</span>
      {onEdit && <button className="btn btn-ghost btn-sm" onClick={onEdit}>ویرایش</button>}
    </div>
  );
}
