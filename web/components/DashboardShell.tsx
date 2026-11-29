'use client';

import Link from 'next/link';
import { usePathname, useRouter } from 'next/navigation';
import { useEffect } from 'react';
import { AccountProvider, useAccount } from '@/lib/account';
import { can } from '@/lib/perms';
import { useAuth } from '@/lib/auth';
import { IconChart, IconHome, IconInbox, IconSettings, IconSupport } from './icons';
import InstallPrompt from './InstallPrompt';
import { Spinner } from './ui';

type Tab = { href: string; label: string; Icon: typeof IconHome; match: (p: string) => boolean };
const TABS: Tab[] = [
  { href: '/dashboard', label: 'خانه', Icon: IconHome,
    match: (p: string) => p === '/dashboard' || p.startsWith('/dashboard/dm') || p.startsWith('/dashboard/comments') },
  { href: '/dashboard/inbox', label: 'دایرکت', Icon: IconInbox, match: (p: string) => p.startsWith('/dashboard/inbox') },
  { href: '/dashboard/logs', label: 'گزارش‌ها', Icon: IconChart, match: (p: string) => p.startsWith('/dashboard/logs') },
  { href: '/dashboard/support', label: 'پشتیبانی', Icon: IconSupport, match: (p: string) => p.startsWith('/dashboard/support') },
  { href: '/dashboard/settings', label: 'تنظیمات', Icon: IconSettings,
    match: (p: string) => ['settings', 'accounts', 'billing', 'team'].some((x) => p.startsWith('/dashboard/' + x)) },
];

function TabBar({ path }: { path: string }) {
  const { isDelegate } = useAuth();
  const { selected } = useAccount();
  // A page delegate only gets the screens their permissions open (+ settings, to accept invites and log out).
  const tabs = !isDelegate ? TABS : TABS.filter((t) =>
    t.href === '/dashboard' || t.href === '/dashboard/settings' || (t.href === '/dashboard/inbox' && can(selected?.perms, 'Inbox')));
  return (
    <nav className="tabbar" aria-label="منوی اصلی" style={{ gridTemplateColumns: `repeat(${tabs.length}, 1fr)` }}>
      {tabs.map(({ href, label, Icon, match }) => (
        <Link key={href} href={href} className="tab" aria-current={match(path) ? 'page' : undefined}>
          <Icon /> <span>{label}</span>
        </Link>
      ))}
    </nav>
  );
}

export default function DashboardShell({ children }: { children: React.ReactNode }) {
  const { ready, token } = useAuth();
  const router = useRouter();
  const path = usePathname() ?? '';

  useEffect(() => { if (ready && !token) router.replace('/login'); }, [ready, token, router]);

  if (!ready || !token) {
    return <div style={{ minHeight: '100dvh', display: 'grid', placeItems: 'center' }}><Spinner /></div>;
  }

  // The automation wizard takes the whole screen: no tab bar, nothing to distract from the current question.
  const immersive = /^\/dashboard\/(dm|comments)\/new$/.test(path) || /^\/dashboard\/automations\/[^/]+$/.test(path)
    || /^\/dashboard\/inbox\/[^/]+$/.test(path);   // a thread opens full screen, like a chat app
  if (immersive) return <AccountProvider>{children}</AccountProvider>;

  return (
    <AccountProvider>
      <div className="app">
        <main className="app-main">{children}</main>
        <TabBar path={path} />
        <InstallPrompt />
      </div>
    </AccountProvider>
  );
}
