'use client';

import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react';
import { api } from './api';
import { useAuth } from './auth';
import type { Account } from './types';

const KEY = 'ps_account';

interface AccountState {
  loading: boolean;
  accounts: Account[];
  selected: Account | null;
  select: (id: string) => void;
  reload: () => Promise<void>;
}
const Ctx = createContext<AccountState | null>(null);

export function AccountProvider({ children }: { children: React.ReactNode }) {
  const { token } = useAuth();
  const [accounts, setAccounts] = useState<Account[]>([]);
  const [loading, setLoading] = useState(true);
  const [selId, setSelId] = useState<string | null>(null);

  const reload = useCallback(async () => {
    try { setAccounts(await api<Account[]>('/api/accounts')); } catch { /* the page shows its own error */ }
    finally { setLoading(false); }
  }, []);

  useEffect(() => {
    try { setSelId(localStorage.getItem(KEY)); } catch { /* private mode */ }
  }, []);
  useEffect(() => { if (token) void reload(); }, [token, reload]);

  const select = useCallback((id: string) => {
    setSelId(id);
    try { localStorage.setItem(KEY, id); } catch { /* ignore */ }
  }, []);

  const value = useMemo<AccountState>(() => {
    const selected = accounts.find((a) => a.id === selId) ?? accounts[0] ?? null;
    return { loading, accounts, selected, select, reload };
  }, [accounts, selId, loading, select, reload]);

  return <Ctx.Provider value={value}>{children}</Ctx.Provider>;
}

export function useAccount(): AccountState {
  const v = useContext(Ctx);
  if (!v) throw new Error('useAccount must be used inside AccountProvider');
  return v;
}
