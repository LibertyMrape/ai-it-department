import type { ReactNode } from 'react'
import { Badge } from './ui/badge'
import { Card, CardContent } from './ui/card'
import { cn } from '@/lib/utils'
import { Loader2 } from 'lucide-react'

export function PageHeader({ title, description, actions }: { title: string; description?: string; actions?: ReactNode }) {
  return (
    <div className="mb-6 flex flex-wrap items-end justify-between gap-3">
      <div>
        <h1 className="text-2xl font-semibold tracking-tight">{title}</h1>
        {description && <p className="mt-1 max-w-2xl text-sm text-muted-foreground">{description}</p>}
      </div>
      {actions && <div className="flex gap-2">{actions}</div>}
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
  return <div className="rounded-lg border border-dashed border-border p-8 text-center text-sm text-muted-foreground">{children}</div>
}

export function Stat({ label, value, hint, tone }: { label: string; value: ReactNode; hint?: string; tone?: 'good' | 'warn' | 'bad' }) {
  return (
    <Card>
      <CardContent className="p-5">
        <p className="text-xs font-medium uppercase tracking-wide text-muted-foreground">{label}</p>
        <p className={cn('mt-2 text-3xl font-semibold', tone === 'good' && 'text-success', tone === 'warn' && 'text-warning', tone === 'bad' && 'text-destructive')}>{value}</p>
        {hint && <p className="mt-1 text-xs text-muted-foreground">{hint}</p>}
      </CardContent>
    </Card>
  )
}

export function SeverityBadge({ severity }: { severity: string }) {
  const v = severity === 'Critical' ? 'destructive' : severity === 'Warning' ? 'warning' : 'secondary'
  return <Badge variant={v}>{severity}</Badge>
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
