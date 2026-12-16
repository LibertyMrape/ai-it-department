import { BRAND } from '@/lib/brand'
import { useState, type ReactNode } from 'react'
import { Link, NavLink, useLocation, useNavigate } from 'react-router-dom'
import {
  Bell, Bot, Briefcase, Building2, ClipboardCheck, CreditCard, FileBarChart, Globe, LayoutDashboard, LifeBuoy, LogOut, Menu, ScrollText, Settings, Sparkles, Users, Wrench, X,
} from 'lucide-react'
import { useAuth } from '@/lib/auth'
import { cn } from '@/lib/utils'
import { roleName } from './common'
import { Logo } from './Logo'
import { ErrorBoundary } from './ErrorBoundary'

interface NavItem { to: string; label: string; icon: typeof Bell; show: boolean; tag?: string }

const initials = (name: string) =>
  name.split(/\s+/).filter(Boolean).slice(0, 2).map((p) => p[0]!.toUpperCase()).join('') || '?'

export function Layout({ children }: { children: ReactNode }) {
  const { me, signOut } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()
  const [open, setOpen] = useState(false)
  if (!me) return null
  const a = me.isApprover
  const groups: { title: string; items: NavItem[] }[] = [
    {
      title: 'Workspace',
      items: [
        { to: '/', label: 'Overview', icon: LayoutDashboard, show: true },
        { to: '/assistant', label: 'AI assistant', icon: Bot, show: true, tag: 'AI' },
        { to: '/help', label: a ? 'Help desk' : 'Ask IT', icon: LifeBuoy, show: true },
        { to: '/fixes', label: a ? 'Fixes & approvals' : 'Fix a problem', icon: Wrench, show: true },
        { to: '/alerts', label: 'Alerts', icon: Bell, show: a },
      ],
    },
    {
      title: 'Monitoring',
      items: [
        { to: '/sites', label: 'Websites', icon: Globe, show: a },
        { to: '/offices', label: 'Offices & agents', icon: Building2, show: a },
        { to: '/compliance', label: 'Compliance', icon: ClipboardCheck, show: a },
        { to: '/reports', label: 'Reports', icon: FileBarChart, show: a },
      ],
    },
    {
      title: 'Administration',
      items: [
        { to: '/team', label: 'Team', icon: Users, show: a },
        { to: '/audit', label: 'Audit log', icon: ScrollText, show: a },
        { to: '/billing', label: 'Plan & billing', icon: CreditCard, show: me.role === 'Owner' },
        { to: '/settings', label: 'Settings', icon: Settings, show: true },
        { to: '/provider', label: 'Provider console', icon: Briefcase, show: me.isPlatformAdmin },
      ],
    },
  ]
  const current = groups.flatMap((g) => g.items).find((i) => (i.to === '/' ? location.pathname === '/' : location.pathname.startsWith(i.to)))

  async function leave() {
    await signOut()
    navigate('/login')
  }

  const nav = (
    <nav className="flex flex-1 flex-col gap-6 overflow-y-auto px-3 py-5" aria-label="Main">
      {groups.map((g) => {
        const items = g.items.filter((i) => i.show)
        if (items.length === 0) return null
        return (
          <div key={g.title}>
            <p className="px-3 pb-2 text-[11px] font-semibold uppercase tracking-wider text-sidebar-foreground/45">{g.title}</p>
            <div className="grid gap-0.5">
              {items.map((i) => (
                <NavLink
                  key={i.to}
                  to={i.to}
                  end={i.to === '/'}
                  onClick={() => setOpen(false)}
                  className={({ isActive }) =>
                    cn(
                      'relative flex h-9 items-center gap-3 rounded-md px-3 text-sm text-sidebar-foreground/75 transition-colors hover:bg-white/5 hover:text-white',
                      isActive && 'bg-white/10 font-medium text-white before:absolute before:inset-y-2 before:left-0 before:w-0.5 before:rounded-full before:bg-highlight',
                    )
                  }
                >
                  <i.icon className="h-4 w-4 shrink-0" />
                  <span className="truncate">{i.label}</span>
                  {i.tag && <span className="ml-auto rounded bg-highlight/15 px-1.5 py-0.5 text-[10px] font-semibold text-highlight">{i.tag}</span>}
                </NavLink>
              ))}
            </div>
          </div>
        )
      })}
    </nav>
  )

  return (
    <div className="flex h-full">
      <aside
        className={cn(
          'fixed inset-y-0 left-0 z-40 flex w-64 shrink-0 flex-col bg-sidebar text-sidebar-foreground transition-transform lg:static lg:translate-x-0',
          open ? 'translate-x-0' : '-translate-x-full',
        )}
      >
        <div className="flex h-16 items-center gap-3 border-b border-white/10 px-5">
          <Logo />
          <div className="min-w-0">
            <p className="truncate text-sm font-semibold text-white">{BRAND}</p>
            <p className="truncate text-xs text-sidebar-foreground/60">AI IT department</p>
          </div>
          <button className="ml-auto rounded p-1 hover:bg-white/10 lg:hidden" onClick={() => setOpen(false)} aria-label="Close menu">
            <X className="h-5 w-5" />
          </button>
        </div>
        {nav}
        <div className="border-t border-white/10 p-3">
          <div className="flex items-center gap-3 rounded-md px-2 py-2">
            <div className="grid h-8 w-8 shrink-0 place-items-center rounded-full bg-white/10 text-xs font-semibold text-white">{initials(me.name)}</div>
            <div className="min-w-0 flex-1">
              <p className="truncate text-sm font-medium text-white">{me.name}</p>
              <p className="truncate text-xs text-sidebar-foreground/60">{roleName(me.role)}</p>
            </div>
            <button onClick={leave} className="rounded p-1.5 text-sidebar-foreground/70 hover:bg-white/10 hover:text-white" aria-label="Sign out" title="Sign out">
              <LogOut className="h-4 w-4" />
            </button>
          </div>
        </div>
      </aside>
      {open && <div className="fixed inset-0 z-30 bg-black/40 lg:hidden" onClick={() => setOpen(false)} />}

      <div className="flex min-w-0 flex-1 flex-col">
        <header className="flex h-16 shrink-0 items-center gap-3 border-b border-border bg-card px-4 sm:px-8">
          <button className="rounded p-1 hover:bg-muted lg:hidden" onClick={() => setOpen(true)} aria-label="Open menu">
            <Menu className="h-5 w-5" />
          </button>
          <div className="min-w-0">
            <p className="truncate text-sm font-semibold">{me.organisation.name}</p>
            <p className="hidden truncate text-xs text-muted-foreground sm:block">{current?.label ?? BRAND}</p>
          </div>
          <div className="ml-auto flex items-center gap-2">
            {me.organisation.isDemo && (
              <span className="hidden rounded-full border border-warning/30 bg-warning/10 px-2.5 py-1 text-xs font-medium text-warning sm:inline">Demo, read-only</span>
            )}
            <Link
              to="/assistant"
              className={cn(
                'inline-flex items-center gap-1.5 rounded-full border px-2.5 py-1 text-xs font-medium transition-colors',
                me.ai.enabled ? 'border-accent/30 bg-accent/10 text-accent hover:bg-accent/15' : 'border-border text-muted-foreground hover:bg-muted',
              )}
              title={me.ai.enabled ? `AI model: ${me.ai.model ?? 'on'}` : 'AI model not switched on yet'}
            >
              <Sparkles className="h-3.5 w-3.5" /> {me.ai.enabled ? 'AI on' : 'AI off'}
            </Link>
          </div>
        </header>
        {me.organisation.isDemo ? (
          <div className="flex flex-wrap items-center justify-between gap-2 border-b border-warning/20 bg-warning/5 px-4 py-2 text-xs sm:px-8">
            <span>You're looking at a sample practice. Ask IT and the AI assistant work; other changes are switched off.</span>
            <button onClick={async () => { await signOut(); navigate('/register') }} className="font-semibold text-primary underline-offset-4 hover:underline">
              Create your own free account
            </button>
          </div>
        ) : me.organisation.status !== 'Active' && (
          <div className="border-b border-accent/20 bg-accent/5 px-4 py-2 text-xs sm:px-8">
            {me.organisation.status === 'Trial'
              ? `Free trial until ${new Date(me.organisation.trialEndsAt).toLocaleDateString()}.`
              : `Subscription status: ${me.organisation.status}. Contact your provider.`}
          </div>
        )}
        <main className="flex-1 overflow-y-auto px-4 py-8 sm:px-8">
          <div className="mx-auto w-full max-w-6xl"><ErrorBoundary resetKey={location.pathname}>{children}</ErrorBoundary></div>
        </main>
      </div>
    </div>
  )
}
