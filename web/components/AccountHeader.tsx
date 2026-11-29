'use client';

import Link from 'next/link';
import { useState } from 'react';
import { useAccount } from '@/lib/account';
import type { Account } from '@/lib/types';
import { IconCheck, IconChevronDown, IconPlus } from './icons';
import { Sheet } from './ui';

export function Avatar({ acc, size = 44 }: { acc: Pick<Account, 'username' | 'profilePhotoUrl'> | null; size?: number }) {
  const [bad, setBad] = useState(false);
  const letter = (acc?.username ?? '?').slice(0, 1).toUpperCase();
  return (
    <span className="avatar" style={{ width: size, height: size, fontSize: size * 0.42 }} aria-hidden="true">
      {acc?.profilePhotoUrl && !bad
        // eslint-disable-next-line @next/next/no-img-element
        ? <img src={acc.profilePhotoUrl} alt="" referrerPolicy="no-referrer" onError={() => setBad(true)} />
        : letter}
    </span>
  );
}

// The "choose a page" bottom sheet, shared by the page header and the inbox header.
export function AccountPickerSheet({ open, onClose }: { open: boolean; onClose: () => void }) {
  const { accounts, selected, select } = useAccount();
  if (!selected) return null;
  return (
      <Sheet open={open} onClose={onClose} title="انتخاب پیج">
        <div role="radiogroup" aria-label="پیج‌ها" className="stack">
          {accounts.map((a) => (
            <button key={a.id} role="radio" aria-checked={a.id === selected.id} className="choice"
              onClick={() => { select(a.id); onClose(); }}>
              <Avatar acc={a} size={40} />
              <span className="grow"><b className="ltr">@{a.username}</b><span className="muted">{a.isActive ? 'متصل' : 'غیرفعال'}</span></span>
              {a.id === selected.id && <IconCheck style={{ width: 22, height: 22, color: 'var(--brand)' }} />}
            </button>
          ))}
        </div>
        <Link href="/dashboard/accounts" className="btn btn-ghost btn-block" onClick={() => onClose()}>مدیریت و افزودن پیج</Link>
      </Sheet>
  );
}

// Top of the home / reports pages: which Instagram page is being managed. Tap to switch when there are several.
export default function AccountHeader({ hint }: { hint?: string }) {
  const { accounts, selected, select, loading } = useAccount();
  const [open, setOpen] = useState(false);

  if (loading) return <div className="skeleton" style={{ height: 64 }} />;
  if (!selected) {
    return (
      <Link href="/dashboard/accounts" className="acc-head acc-empty">
        <span className="item-ico"><IconPlus /></span>
        <span><b>پیج اینستاگرام را وصل کن</b><span className="muted small" style={{ display: 'block' }}>بدون پیج، اتوماسیون کار نمی‌کند.</span></span>
      </Link>
    );
  }
  const many = accounts.length > 1;
  return (
    <>
      <button className="acc-head" onClick={() => setOpen(true)} aria-haspopup="dialog" aria-label={`پیج فعلی: ${selected.username}. برای تغییر پیج بزن`}>
        <Avatar acc={selected} />
        <span className="grow" style={{ textAlign: 'start' }}>
          <b className="ltr" style={{ display: 'block' }}>@{selected.username}</b>
          <span className="muted small">{hint ?? (many ? 'برای تغییر پیج بزن' : 'پیج فعال')}</span>
        </span>
        <IconChevronDown style={{ width: 20, height: 20, opacity: .5 }} />
      </button>
      <AccountPickerSheet open={open} onClose={() => setOpen(false)} />
    </>
  );
}
