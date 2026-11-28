import { redirect } from 'next/navigation';
// The old combined list was split into two: direct replies and comment replies (both are reachable from the home page).
export default function Page() { redirect('/dashboard'); }
