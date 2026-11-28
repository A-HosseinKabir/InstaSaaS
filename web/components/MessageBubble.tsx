'use client';

import type { ResponseDto } from '@/lib/types';
import { parseButtons, parseShowcase } from '@/lib/messages';

// One outgoing message, rendered like a chat bubble. Used by the builder and by the final preview.
export default function MessageBubble({ r }: { r: ResponseDto }) {
  switch (r.messageType) {
    case 'Image':
      // eslint-disable-next-line @next/next/no-img-element
      return <img className="msg-img" src={r.content} alt="تصویر پیام" loading="lazy" referrerPolicy="no-referrer" />;
    case 'Video':
      return <video className="msg-img" src={r.content} controls preload="metadata" playsInline />;
    case 'Audio':
      return <audio className="msg-audio" src={r.content} controls preload="metadata" />;
    case 'Showcase': {
      const sc = parseShowcase(r);
      return (
        <div className="showcase" aria-label="ویترین">
          {sc?.elements.map((c, i) => (
            <div key={i} className="showcase-card">
              {/* eslint-disable-next-line @next/next/no-img-element */}
              {c.imageUrl ? <img src={c.imageUrl} alt="" loading="lazy" referrerPolicy="no-referrer" /> : <div className="ph" />}
              <div className="showcase-body">
                <b>{c.title}</b>
                {c.subtitle && <span>{c.subtitle}</span>}
                {c.buttons?.map((b, k) => <span key={k} className="showcase-btn">{b.title}</span>)}
              </div>
            </div>
          ))}
        </div>
      );
    }
    case 'Button': {
      const bc = parseButtons(r);
      return (<>{bc?.message}{bc?.buttons?.map((b, k) => <span key={k} className="msg-btn">{b.title}</span>)}</>);
    }
    default:
      return <>{r.content}</>;
  }
}
