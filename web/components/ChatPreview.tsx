import type { ReplyChannel, ResponseDto, TriggerType } from '@/lib/types';
import MessageBubble from './MessageBubble';
import { IconLock } from './icons';

export default function ChatPreview({ trigger, sample, responses, publicReply, gate }: {
  trigger: TriggerType; sample: string; responses: ResponseDto[];
  publicReply?: string | null; gate?: { text: string; button: string } | null; channel?: ReplyChannel;
}) {
  return (
    <div className="chat" role="img" aria-label="پیش‌نمایش گفتگو با مشتری">
      <div className="msg msg-meta">{trigger === 'Comment' ? 'مشتری زیر پست کامنت می‌گذارد' : 'مشتری در دایرکت پیام می‌دهد'}</div>
      <div className="msg msg-in">{sample || '…'}</div>
      {publicReply && (<><div className="msg msg-meta">زیر همان کامنت جواب عمومی داده می‌شود</div><div className="msg msg-out">{publicReply}</div></>)}
      {responses.length > 0 && trigger === 'Comment' && <div className="msg msg-meta">پاسخ در دایرکت ارسال می‌شود</div>}
      {gate && (
        <>
          <div className="msg msg-out">{gate.text}<span className="msg-btn">{gate.button}</span><div className="msg-lock"><IconLock /> اگر فالو نکرده باشد، همین پیام دوباره فرستاده می‌شود</div></div>
          <div className="msg msg-meta">بعد از فالو و زدن دکمه:</div>
        </>
      )}
      {responses.map((r, i) => (
        <div key={i} className="msg msg-out">
          <MessageBubble r={r} />
        </div>
      ))}
    </div>
  );
}
