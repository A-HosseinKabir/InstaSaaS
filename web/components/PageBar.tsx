'use client';

import { useState } from 'react';
import { api, errorText } from '@/lib/api';
import { useAccount } from '@/lib/account';
import { useAuth } from '@/lib/auth';
import AccountHeader, { AccountPickerSheet } from './AccountHeader';
import { IconChevronDown, IconGhost, IconGhostOff } from './icons';
import { useToast } from './ui';

// Top bar of the home, reports and inbox screens: the active page's @username in the middle (tap = switch page when
// there are several). `ghost` adds the ghost-mode switch at the start (right in RTL).
export default function PageBar({ ghost = false }: { ghost?: boolean }) {
  const { selected, accounts, loading, reload } = useAccount();
  const { canEdit } = useAuth();
  const { toast } = useToast();
  const [pick, setPick] = useState(false);

  if (loading) return <div className="skeleton" style={{ height: 52 }} />;
  if (!selected) return <AccountHeader />;

  const many = accounts.length > 1;
  const on = selected.ghostMode;

  async function toggleGhost() {
    if (!selected) return;
    const next = !selected.ghostMode;
    try {
      await api(`/api/accounts/${selected.id}/ghost`, { method: 'PUT', body: { enabled: next } });
      await reload();
      toast(next ? 'حالت روح روشن شد: پیام‌ها برای مشتری «دیده‌شده» نمی‌شوند.' : 'حالت روح خاموش شد: با باز کردن هر گفتگو، پیام‌ها برای مشتری «دیده‌شده» می‌شوند.');
    } catch (e) { toast(errorText(e), 'err'); }
  }

  return (
    <>
      <div className="inbox-bar">
        {ghost ? (
          <button className="icon-btn ghost-btn" onClick={() => void toggleGhost()} disabled={!canEdit}
            aria-pressed={on} aria-label={on ? 'حالت روح روشن است. برای خاموش کردن بزن' : 'حالت روح خاموش است. برای روشن کردن بزن'}
            title={on ? 'حالت روح روشن: دیده‌شدن ثبت نمی‌شود' : 'حالت روح خاموش: پیام‌ها دیده‌شده می‌شوند'}>
            {on ? <IconGhost /> : <IconGhostOff />}
          </button>
        ) : <span aria-hidden="true" />}
        {many ? (
          <button className="page-switch" onClick={() => setPick(true)} aria-haspopup="dialog" aria-label={`پیج فعلی: ${selected.username}. برای تغییر پیج بزن`}>
            <b className="ltr">{selected.username}</b><IconChevronDown style={{ width: 18, height: 18, opacity: .6 }} />
          </button>
        ) : <span className="page-switch static"><b className="ltr">{selected.username}</b></span>}
        <span aria-hidden="true" />
      </div>
      {many && <AccountPickerSheet open={pick} onClose={() => setPick(false)} />}
    </>
  );
}
