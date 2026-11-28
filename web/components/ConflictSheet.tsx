'use client';

import { faNum } from '@/lib/format';
import type { KeywordConflict, ReplyChannel } from '@/lib/types';
import MessageBubble from './MessageBubble';
import { Sheet } from './ui';

const SCOPE_DM = { AllMessages: 'هر پیام', StoryReplyOnly: 'فقط ریپلای استوری' } as const;
const SCOPE_CM = { AllPosts: 'همهٔ پست‌ها', SpecificPosts: 'پست‌های انتخابی', Live: 'کامنت‌های لایو' } as const;
const channelLabel = (c: ReplyChannel) => (c === 'Comment, Dm' ? 'کامنت عمومی + دایرکت' : c === 'Comment' ? 'فقط کامنت عمومی' : 'فقط دایرکت');

function Line({ k, v }: { k: string; v: string }) {
  return <div className="summary-row"><span className="muted">{k}</span><span className="v">{v}</span></div>;
}

function ConflictCard({ c, words }: { c: KeywordConflict; words: string[] }) {
  const wordLabel = (w: string) => (w === '*' ? 'همهٔ پیام‌ها' : w);
  const st = c.settings;
  const isComment = st.commentScope !== 'AllPosts' || st.replyChannel !== 'Dm' || !!st.publicReplyText;
  return (
    <section className="card conflict-card">
      <div className="chips" aria-label="کلمات تکراری">{words.map((w) => <span key={w} className="chip">{wordLabel(w)}</span>)}</div>
      <div className="summary">
        <Line k="کلمات" v={c.matchAll ? 'هر پیام' : c.allKeywords.split(',').join('، ')} />
        {isComment
          ? <Line k="محدوده" v={st.commentScope === 'SpecificPosts' ? `${SCOPE_CM.SpecificPosts} (${faNum(st.postCount)})` : SCOPE_CM[st.commentScope]} />
          : <Line k="محدوده" v={SCOPE_DM[st.dmScope]} />}
        {isComment && <Line k="نوع پاسخ" v={channelLabel(st.replyChannel)} />}
        {st.publicReplyText && <Line k="پاسخ عمومی" v={st.publicReplyText} />}
        <Line k="فقط برای فالوورها" v={st.requireFollow ? 'بله' : 'خیر'} />
        {st.requireFollow && <Line k="متن درخواست فالو" v={st.followNoticeText || 'متن پیش‌فرض'} />}
        {st.requireFollow && <Line k="دکمهٔ فالو" v={st.followButtonText || 'فالو کردم'} />}
      </div>
      <p className="small" style={{ margin: '12px 0 6px' }}><b>پیام‌های تنظیم قبلی ({faNum(c.responses.length)}):</b></p>
      <div className="tg-chat conflict-chat">
        {c.responses.map((r, i) => (
          <div key={i} className={`tg-msg tg-static ${r.messageType !== 'Text' && r.messageType !== 'Button' ? 'tg-media' : ''}`}>
            <MessageBubble r={r} /><span className="tg-n">{faNum(i + 1)}</span>
          </div>
        ))}
      </div>
    </section>
  );
}

// Information only (no decision to take): another automation also answers the same message, so the customer gets both.
export function OverlapSheet({ overlaps, newKeyword, onClose }: { overlaps: KeywordConflict[] | null; newKeyword: string; onClose: () => void }) {
  const list = [...new Map((overlaps ?? []).map((c) => [c.automationId, c])).values()];
  return (
    <Sheet open={list.length > 0} onClose={onClose} title="هم‌پوشانی با تنظیم قبلی"
      footer={<button className="btn btn-primary btn-block" onClick={onClose}>بستن</button>}>
      <p className="muted">
        اگر مشتری مثلاً «{(list[0] && !list[0].matchAll ? list[0].allKeywords.split(',')[0] : newKeyword) || 'تست'}» را بفرستد،
        هم پیامِ تنظیم قبلی (پایین) برایش می‌رود و هم پیامی که الان می‌سازی. هر دو ارسال می‌شوند.
      </p>
      {list.map((c) => <ConflictCard key={c.automationId} c={c} words={[]} />)}
    </Sheet>
  );
}

// Shown when a keyword is already used by another active automation (same page, same trigger, overlapping scope).
// Shows the OLD automation completely (settings + every message) so the user knows what they would be deleting.
export default function ConflictSheet({ conflicts, busy, onDeleteOld, onGiveUp }: {
  conflicts: KeywordConflict[] | null; busy: boolean; onDeleteOld: () => void; onGiveUp: () => void;
}) {
  const groups = new Map<string, { c: KeywordConflict; words: string[] }>();
  for (const c of conflicts ?? []) {
    const g = groups.get(c.automationId);
    if (g) g.words.push(c.keyword); else groups.set(c.automationId, { c, words: [c.keyword] });
  }
  const wordLabel = (w: string) => (w === '*' ? 'همهٔ پیام‌ها' : w);
  return (
    <Sheet open={!!conflicts && conflicts.length > 0} onClose={onGiveUp} title="این کلمه قبلاً تنظیم شده"
      footer={
        <div className="stack" style={{ gap: 10 }}>
          <button className="btn btn-danger btn-block" onClick={onDeleteOld} disabled={busy}>{busy ? 'کمی صبر کن…' : 'حذف تنظیم قبلی و ادامه'}</button>
          <button className="btn btn-ghost btn-block" onClick={onGiveUp} disabled={busy}>منصرف شدم، این کلمه را اضافه نکن</button>
        </div>
      }>
      <p className="muted">برای هر کلمه فقط یک تنظیم فعال می‌تواند وجود داشته باشد. اگر ادامه بدهی، تنظیم قبلی که پایین می‌بینی پاک می‌شود.</p>
      {[...groups.values()].map(({ c, words }) => <ConflictCard key={c.automationId} c={c} words={words} />)}
    </Sheet>
  );
}
