import { BRAND } from '@/lib/brand'
import { useState, type ReactNode } from 'react'
import { NavLink, useNavigate } from 'react-router-dom'
import {
  Bell, Building2, ClipboardCheck, CreditCard, FileBarChart, Globe, LayoutDashboard, LifeBuoy, LogOut, Menu, ScrollText, Settings, ShieldCheck, Users, Wrench, X, Briefcase,
} from 'lucide-react'
import { useAuth } from '@/lib/auth'
import { cn } from '@/lib/utils'
import { roleName } from './common'
import { Button } from './ui/button'

interface NavItem { to: string; label: string; icon: typeof Bell; show: boolean }

export function Layout({ children }: { children: ReactNode }) {
  const { me, signOut } = useAuth()
  const navigate = useNavigate()
  const [open, setOpen] = useState(false)
  if (!me) return null
  const a = me.isApprover
  const groups: { title: string; items: NavItem[] }[] = [
    {
      title: 'Workspace',
      items: [
        { to: '/', label: 'Overview', icon: LayoutDashboard, show: true },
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

  const nav = (
    <nav className="flex flex-1 flex-col gap-6 overflow-y-auto px-3 py-4">
      {groups.map((g) => {
        const items = g.items.filter((i) => i.show)
        if (items.length === 0) return null
        return (
          <div key={g.title}>
            <p className="px-3 pb-2 text-[11px] font-semibold uppercase tracking-wider text-sidebar-foreground/50">{g.title}</p>
            <div className="grid gap-0.5">
              {items.map((i) => (
                <NavLink
                  key={i.to}
                  to={i.to}
                  end={i.to === '/'}
                  onClick={() => setOpen(false)}
                  className={({ isActive }) =>
                    cn('flex items-center gap-3 rounded-lg px-3 py-2 text-sm text-sidebar-foreground/80 transition-colors hover:bg-white/5 hover:text-white', isActive && 'bg-white/10 text-white')
                  }
                >
                  <i.icon className="h-4 w-4" /> {i.label}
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
      <aside className={cn('fixed inset-y-0 left-0 z-40 flex w-64 flex-col bg-sidebar text-sidebar-foreground transition-transform lg:static lg:translate-x-0', open ? 'translate-x-0' : '-translate-x-full')}>
        <div className="flex items-center gap-3 border-b border-white/10 px-5 py-4">
          <div className="grid h-9 w-9 place-items-center rounded-lg bg-accent text-sm font-black text-accent-foreground">IT</div>
          <div className="min-w-0">
            <p className="truncate text-sm font-semibold text-white">{BRAND}</p>
            <p className="truncate text-xs text-sidebar-foreground/60">{me.organisation.name}</p>
          </div>
          <button className="ml-auto lg:hidden" onClick={() => setOpen(false)} aria-label="Close menu">
            <X className="h-5 w-5" />
          </button>
        </div>
        {nav}
        <div className="border-t border-white/10 p-4">
          <p className="truncate text-sm font-medium text-white">{me.name}</p>
          <p className="mb-3 flex items-center gap-1 text-xs text-sidebar-foreground/60">
            <ShieldCheck className="h-3 w-3" /> {roleName(me.role)}
          </p>
          <Button
            variant="ghost"
            size="sm"
            className="w-full justify-start text-sidebar-foreground hover:bg-white/10 hover:text-white"
            onClick={async () => {
              await signOut()
              navigate('/login')
            }}
          >
            <LogOut /> Sign out
          </Button>
        </div>
      </aside>
      {open && <div className="fixed inset-0 z-30 bg-black/40 lg:hidden" onClick={() => setOpen(false)} />}
      <div className="flex min-w-0 flex-1 flex-col">
        <header className="flex items-center gap-3 border-b border-border bg-card px-4 py-3 lg:hidden">
          <button onClick={() => setOpen(true)} aria-label="Open menu">
            <Menu className="h-5 w-5" />
          </button>
          <span className="font-semibold">{BRAND}</span>
        </header>
        {me.organisation.status !== 'Active' && (
          <div className="border-b border-accent/40 bg-accent/10 px-6 py-2 text-xs text-foreground">
            {me.organisation.status === 'Trial'
              ? `Free trial until ${new Date(me.organisation.trialEndsAt).toLocaleDateString()}.`
              : `Subscription status: ${me.organisation.status}. Contact your provider.`}
          </div>
        )}
        <main className="flex-1 overflow-y-auto px-4 py-6 sm:px-8">
          <div className="mx-auto max-w-6xl">{children}</div>
        </main>
      </div>
    </div>
  )
}
