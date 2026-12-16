import type { ReactNode } from 'react'
import { Badge } from './ui/badge'
import { Card, CardContent } from './ui/card'
import { cn } from '@/lib/utils'
import { AlertTriangle, Info, Loader2, OctagonAlert, type LucideIcon } from 'lucide-react'

export function PageHeader({ title, description, actions }: { title: string; description?: string; actions?: ReactNode }) {
  return (
    <div className="mb-8 flex flex-col gap-4 sm:flex-row sm:items-start sm:justify-between">
      <div className="min-w-0">
        <h1 className="text-2xl font-semibold tracking-tight text-foreground">{title}</h1>
        {description && <p className="mt-1.5 max-w-2xl text-sm leading-relaxed text-muted-foreground">{description}</p>}
      </div>
      {actions && <div className="flex shrink-0 flex-wrap items-center gap-2">{actions}</div>}
    </div>
  )
}

/** A heading inside a page, above a list or a group of cards. */
export function SectionTitle({ children, actions }: { children: ReactNode; actions?: ReactNode }) {
  return (
    <div className="mb-3 flex min-h-8 items-center justify-between gap-3">
      <h2 className="text-sm font-semibold uppercase tracking-wide text-muted-foreground">{children}</h2>
      {actions}
    </div>
  )
}

export function Loading() {
  return (
    <div className="flex items-center gap-2 p-6 text-sm text-muted-foreground">
      <Loader2 className="h-4 w-4 animate-spin" /> Loading…
    </div>
  )
}

export function ErrorNote({ error }: { error: string | null }) {
  if (!error) return null
  return <div className="mb-4 rounded-lg border border-destructive/30 bg-destructive/5 p-3 text-sm text-destructive">{error}</div>
}

export function Empty({ children }: { children: ReactNode }) {
  return <div className="rounded-lg border border-dashed border-border bg-background/60 px-6 py-10 text-center text-sm text-muted-foreground">{children}</div>
}

export function Stat({ label, value, hint, tone, icon: Icon }: { label: string; value: ReactNode; hint?: string; tone?: 'good' | 'warn' | 'bad'; icon?: LucideIcon }) {
  return (
    <Card>
      <CardContent className="flex items-start justify-between gap-3 p-5">
        <div className="min-w-0">
          <p className="text-xs font-medium uppercase tracking-wide text-muted-foreground">{label}</p>
          <p className={cn('mt-2 text-3xl font-semibold tabular-nums', tone === 'good' && 'text-success', tone === 'warn' && 'text-warning', tone === 'bad' && 'text-destructive')}>{value}</p>
          <p className="mt-1 h-4 text-xs text-muted-foreground">{hint}</p>
        </div>
        {Icon && (
          <div className="grid h-9 w-9 shrink-0 place-items-center rounded-lg bg-secondary text-primary">
            <Icon className="h-4 w-4" />
          </div>
        )}
      </CardContent>
    </Card>
  )
}

export function SeverityBadge({ severity }: { severity: string }) {
  const v = severity === 'Critical' ? 'destructive' : severity === 'Warning' ? 'warning' : 'secondary'
  return <Badge variant={v}>{severity}</Badge>
}

/** A fixed-size severity marker, so titles beside it always line up. */
export function SeverityIcon({ severity }: { severity: string }) {
  const Icon = severity === 'Critical' ? OctagonAlert : severity === 'Warning' ? AlertTriangle : Info
  return (
    <div
      className={cn(
        'grid h-9 w-9 shrink-0 place-items-center rounded-lg',
        severity === 'Critical' ? 'bg-destructive/10 text-destructive' : severity === 'Warning' ? 'bg-warning/10 text-warning' : 'bg-secondary text-primary',
      )}
      aria-hidden
    >
      <Icon className="h-4 w-4" />
    </div>
  )
}

export function GradeBadge({ grade }: { grade?: string | null }) {
  if (!grade) return <Badge variant="outline">Not checked</Badge>
  const v = grade === 'A' || grade === 'B' ? 'success' : grade === 'C' ? 'warning' : 'destructive'
  return <Badge variant={v}>Grade {grade}</Badge>
}

export function VerdictBadge({ verdict, online }: { verdict?: string | null; online?: boolean }) {
  if (online === false) return <Badge variant="destructive">Offline</Badge>
  if (!verdict) return <Badge variant="outline">Waiting for agent</Badge>
  const v = verdict === 'Healthy' ? 'success' : verdict === 'Degraded' ? 'warning' : 'destructive'
  return <Badge variant={v}>{verdict}</Badge>
}

const fixStatusTone: Record<string, 'success' | 'warning' | 'destructive' | 'secondary' | 'accent'> = {
  Succeeded: 'success', AwaitingApproval: 'accent', Queued: 'secondary', Dispatched: 'secondary', Failed: 'destructive',
  NeedsElevation: 'warning', Rejected: 'destructive', Expired: 'secondary', Cancelled: 'secondary', NotSupported: 'warning', Refused: 'warning',
}
const fixStatusText: Record<string, string> = { AwaitingApproval: 'Waiting for approval', Dispatched: 'Running', NeedsElevation: 'Needs admin install', NotSupported: 'Not supported' }

export function FixStatusBadge({ status }: { status: string }) {
  return <Badge variant={fixStatusTone[status] ?? 'secondary'}>{fixStatusText[status] ?? status}</Badge>
}

export const roleName = (r: string) => (r === 'ItApprover' ? 'IT approver' : r === 'Owner' ? 'Owner' : 'Staff')
