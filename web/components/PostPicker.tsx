'use client';

import { useCallback, useEffect, useRef, useState } from 'react';
import { api } from '@/lib/api';
import { faNum } from '@/lib/format';
import type { PostView } from '@/lib/types';
import { IconCheck } from './icons';
import { Notice, Spinner } from './ui';

interface PostsReply { updatedAt: string | null; success: boolean; posts: PostView[] }
const sleep = (ms: number) => new Promise((r) => setTimeout(r, ms));

// Shows the page's latest posts with their covers; the user picks any number of them.
// BoxAPI answers "list posts" asynchronously (webhook), so we request, then poll our own server until fresh data lands.
export default function PostPicker({ accountId, value, onChange }: { accountId: string; value: string[]; onChange: (v: string[]) => void }) {
  const [posts, setPosts] = useState<PostView[]>([]);
  const [state, setState] = useState<'loading' | 'ready' | 'empty' | 'timeout' | 'error'>('loading');
  const alive = useRef(true);
  useEffect(() => { alive.current = true; return () => { alive.current = false; }; }, []);

  const read = useCallback(() => api<PostsReply>(`/api/accounts/${accountId}/posts`), [accountId]);

  const refresh = useCallback(async () => {
    setState('loading');
    try {
      const before = (await read()).updatedAt;
      await api(`/api/accounts/${accountId}/posts/refresh?limit=30`, { method: 'POST' });
      for (let i = 0; i < 15; i++) {
        await sleep(2000);
        if (!alive.current) return;
        const r = await read();
        if (r.updatedAt && r.updatedAt !== before) {
          setPosts(r.posts);
          setState(!r.success ? 'error' : r.posts.length ? 'ready' : 'empty');
          return;
        }
      }
      if (alive.current) setState('timeout');
    } catch { if (alive.current) setState('error'); }
  }, [accountId, read]);

  useEffect(() => {
    (async () => {
      try {
        const r = await read();
        if (!alive.current) return;
        if (r.success && r.posts.length) { setPosts(r.posts); setState('ready'); } else await refresh();
      } catch { if (alive.current) setState('error'); }
    })();
  }, [read, refresh]);

  const toggle = (id: string) => onChange(value.includes(id) ? value.filter((x) => x !== id) : [...value, id]);

  if (state === 'loading') return <div className="card" style={{ textAlign: 'center' }}><Spinner /><p className="muted" style={{ marginTop: 10 }}>در حال گرفتن پست‌های پیج…</p></div>;
  if (state !== 'ready') {
    return (
      <div className="stack">
        <Notice kind={state === 'empty' ? 'info' : 'warn'}>
          {state === 'empty' ? 'این پیج هنوز پستی ندارد.' : state === 'timeout' ? 'پست‌ها دیر رسیدند. دوباره امتحان کن.' : 'گرفتن پست‌ها انجام نشد. دوباره امتحان کن.'}
        </Notice>
        <button className="btn btn-ghost" onClick={refresh}>تلاش دوباره</button>
      </div>
    );
  }
  return (
    <div className="stack">
      <p className="muted small">{value.length ? `${faNum(value.length)} پست انتخاب شده` : 'یک یا چند پست را انتخاب کن.'}</p>
      <ul className="post-grid">
        {posts.map((p) => {
          const on = value.includes(p.id);
          return (
            <li key={p.id}>
              <button type="button" className={`post ${on ? 'on' : ''}`} aria-pressed={on} onClick={() => toggle(p.id)} aria-label={p.caption?.slice(0, 60) || 'پست'}>
                {/* eslint-disable-next-line @next/next/no-img-element */}
                {p.imageUrl ? <img src={p.imageUrl} alt="" loading="lazy" referrerPolicy="no-referrer" /> : <span className="ph" />}
                {on && <span className="post-check"><IconCheck /></span>}
              </button>
            </li>
          );
        })}
      </ul>
      <button className="btn btn-ghost btn-sm" onClick={refresh}>بروزرسانی لیست</button>
    </div>
  );
}
