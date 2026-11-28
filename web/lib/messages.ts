import type { ButtonContent, ResponseDto, ShowcaseContent } from './types';

// A button the user defines under a text message: a link (opens the page) or a text (sent to our DM when tapped).
export type BtnDraft = { kind: 'link' | 'text'; title: string; value: string };
export const SAY_PREFIX = 'say:';
export const MAX_SAY_TEXT = 200;

export const MAX_SHOWCASE_CARDS = 10;
export const MAX_CARD_BUTTONS = 3;

export function parseButtons(r: ResponseDto): ButtonContent | null {
  if (r.messageType !== 'Button') return null;
  try { return JSON.parse(r.content) as ButtonContent; } catch { return null; }
}

export function parseShowcase(r: ResponseDto): ShowcaseContent | null {
  if (r.messageType !== 'Showcase') return null;
  try {
    const sc = JSON.parse(r.content) as ShowcaseContent;
    return sc && Array.isArray(sc.elements) ? sc : null;
  } catch { return null; }
}

export const textMessage = (text: string): ResponseDto => ({ messageType: 'Text', content: text.trim(), requireFollow: false });
export const mediaMessage = (type: 'Image' | 'Audio' | 'Video', url: string): ResponseDto => ({ messageType: type, content: url, requireFollow: false });
export const showcaseMessage = (sc: ShowcaseContent): ResponseDto => ({ messageType: 'Showcase', content: JSON.stringify(sc), requireFollow: false });
export const buttonMessage = (message: string, buttons: BtnDraft[]): ResponseDto =>
  buttons.length === 0
    ? textMessage(message)
    : {
        messageType: 'Button', requireFollow: false,
        content: JSON.stringify({
          message: message.trim(),
          buttons: buttons.map((b) => b.kind === 'link'
            ? { type: 'web_url', title: b.title.trim(), url: b.value.trim() }
            : { type: 'postback', title: b.title.trim(), payload: SAY_PREFIX + b.value.trim() }),
        }),
      };

export function toDrafts(bc: ButtonContent | null): BtnDraft[] {
  return (bc?.buttons ?? []).map((b) => b.type === 'postback'
    ? { kind: 'text' as const, title: b.title, value: (b.payload ?? '').replace(SAY_PREFIX, '') }
    : { kind: 'link' as const, title: b.title, value: b.url ?? '' });
}

export function previewText(r: ResponseDto): string {
  switch (r.messageType) {
    case 'Text': return r.content;
    case 'Image': return '🖼 تصویر';
    case 'Audio': return '🎤 پیام صوتی';
    case 'Video': return '🎬 ویدیو';
    case 'Showcase': return `🗂 ویترین (${parseShowcase(r)?.elements.length ?? 0} کارت)`;
    case 'Button': return parseButtons(r)?.message ?? 'پیام دکمه‌دار';
  }
}

export const isHttps = (u: string) => { try { return new URL(u.trim()).protocol === 'https:'; } catch { return false; } };
