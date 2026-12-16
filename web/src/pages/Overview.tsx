import { useState, type FormEvent } from 'react'
import { Link, useNavigate } from 'react-router-dom'
import { AlertTriangle, ArrowRight, Bell, Bot, Building2, Flag, Globe, LifeBuoy, MessageSquare, Sparkles, Wrench } from 'lucide-react'
import { useApi } from '@/lib/hooks'
import { useAuth } from '@/lib/auth'
import { ago } from '@/lib/utils'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Empty, ErrorNote, GradeBadge, Loading, PageHeader, SeverityBadge, Stat, VerdictBadge } from '@/components/common'

interface Dashboard {
  sites: { id: string; domain: string; lastGrade?: string; lastScore?: number; lastScanAt?: string }[]
  offices: { id: string; name: string; lastVerdict?: string; lastSeenAt?: string; online: boolean }[]
  openAlerts: { id: string; severity: string; title: string; createdAt: string }[]
  openAlertCount: number
  pendingApprovals: number
  openHelpRequests: number
  suspiciousRequests30d: number
  trend: { date: string; kind: string; score: number }[]
  compliance: { framework: string; percent?: number; grade?: string; updatedAt?: string }[]
}

const frameworkName = (f: string) => (f === 'security' ? 'Security basics' : 'Data protection (CDPA)')

function Trend({ points }: { points: { date: string; score: number }[] }) {
  if (points.length < 2) return <p className="text-sm text-muted-foreground">The trend appears after a few days of checks.</p>
  const w = 560
  const h = 120
  const xs = points.map((_, i) => (i / (points.length - 1)) * w)
  const ys = points.map((p) => h - (p.score / 100) * h)
  const d = xs.map((x, i) => `${i === 0 ? 'M' : 'L'}${x.toFixed(1)},${ys[i].toFixed(1)}`).join(' ')
  return (
    <svg viewBox={`0 0 ${w} ${h}`} className="h-32 w-full" role="img" aria-label="Website security score over the last 30 days">
      {[25, 50, 75].map((g) => (
        <line key={g} x1={0} x2={w} y1={h - (g / 100) * h} y2={h - (g / 100) * h} stroke="var(--color-border)" strokeDasharray="4 4" />
      ))}
      <path d={d} fill="none" stroke="var(--color-primary)" strokeWidth={2.5} />
      {xs.map((x, i) => (
        <circle key={i} cx={x} cy={ys[i]} r={3} fill="var(--color-primary)">
          <title>{`${points[i].date}: ${points[i].score}`}</title>
        </circle>
      ))}
    </svg>
  )
}

function AskAi({ enabled, model }: { enabled: boolean; model?: string | null }) {
  const navigate = useNavigate()
  const [q, setQ] = useState('')
  function go(e: FormEvent) {
    e.preventDefault()
    navigate(q.trim() ? `/assistant?q=${encodeURIComponent(q.trim())}` : '/assistant')
  }
  return (
    <Card className="overflow-hidden border-0 bg-sidebar text-sidebar-foreground shadow-md">
      <CardContent className="grid gap-5 p-6 md:grid-cols-[1fr_1.4fr] md:items-center">
        <div className="flex items-start gap-4">
          <div className="grid h-11 w-11 shrink-0 place-items-center rounded-xl bg-accent text-accent-foreground">
            <Bot className="h-5 w-5" />
          </div>
          <div>
            <p className="flex items-center gap-2 text-base font-semibold text-white">
              Your AI IT assistant
              <span className="rounded bg-highlight/15 px-1.5 py-0.5 text-[10px] font-semibold uppercase text-highlight">{enabled ? 'AI on' : 'Basic mode'}</span>
            </p>
            <p className="mt-1 text-sm text-sidebar-foreground/75">
              Ask in plain words: slow internet, a website check, email safety or what IT you need.{enabled && model ? ` Powered by ${model}.` : ''}
            </p>
          </div>
        </div>
        <form onSubmit={go} className="flex gap-2">
          <Input
            value={q}
            onChange={(e) => setQ(e.target.value)}
            placeholder="For example: why is the office Wi-Fi so slow?"
            className="h-11 border-white/15 bg-white/10 text-white placeholder:text-sidebar-foreground/55 focus-visible:ring-highlight"
            aria-label="Ask the AI assistant"
          />
          <Button type="submit" variant="accent" className="h-11 shrink-0 px-5"><Sparkles /> Ask</Button>
        </form>
      </CardContent>
    </Card>
  )
}

export function OverviewPage() {
  const { me } = useAuth()
  const { data, error, loading } = useApi<Dashboard>('/api/org/dashboard')
  if (loading && !data) return <Loading />
  const a = me?.isApprover
  const siteTrend = (data?.trend ?? []).filter((t) => t.kind === 'WebsiteSecurity')
  return (
    <>
      <PageHeader
        title={`Good day, ${me?.name.split(' ')[0] ?? ''}`}
        description={a ? 'Everything your practice needs from IT, in one place.' : 'Ask IT for help or fix a common problem in one click.'}
        actions={
          <Button asChild variant="outline">
            <Link to="/help"><LifeBuoy /> {a ? 'Help desk' : 'Ask IT'}</Link>
          </Button>
        }
      />
      <ErrorNote error={error} />
      {data && (
        <div className="grid gap-6">
          <AskAi enabled={!!me?.ai.enabled} model={me?.ai.model} />
          {a ? (
            <div className="grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-4">
              <Stat label="Open alerts" value={data.openAlertCount} icon={Bell} hint="Needing attention" tone={data.openAlertCount > 0 ? 'warn' : 'good'} />
              <Stat label="Open help requests" value={data.openHelpRequests} icon={MessageSquare} hint="From your staff" />
              <Stat label="Fixes to approve" value={data.pendingApprovals} icon={Wrench} hint="Waiting for a yes" tone={data.pendingApprovals > 0 ? 'warn' : undefined} />
              <Stat label="Suspicious requests" value={data.suspiciousRequests30d} icon={Flag} hint="Last 30 days" tone={data.suspiciousRequests30d > 0 ? 'bad' : 'good'} />
            </div>
          ) : (
            <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
              <Stat label="Your open requests" value={data.openHelpRequests} icon={MessageSquare} hint="IT will reply here" />
              <Card>
                <CardContent className="flex h-full flex-col justify-between gap-3 p-5">
                  <div>
                    <p className="text-xs font-medium uppercase tracking-wide text-muted-foreground">Something not working?</p>
                    <p className="mt-2 text-sm">Fix common problems in one click, without an admin password.</p>
                  </div>
                  <Button asChild size="sm" variant="outline" className="w-fit"><Link to="/fixes">Fix a problem <ArrowRight /></Link></Button>
                </CardContent>
              </Card>
            </div>
          )}

          {a && data.pendingApprovals > 0 && (
            <Card className="border-accent/50 bg-accent/5">
              <CardContent className="flex flex-wrap items-center justify-between gap-3 p-4">
                <p className="flex items-center gap-2 text-sm font-medium"><Wrench className="h-4 w-4 text-accent" />{data.pendingApprovals === 1 ? '1 fix request is' : `${data.pendingApprovals} fix requests are`} waiting for your approval.</p>
                <Button asChild size="sm"><Link to="/fixes">Review <ArrowRight /></Link></Button>
              </CardContent>
            </Card>
          )}

          {a && <div className="grid gap-6 lg:grid-cols-3">
            <Card className="lg:col-span-2">
              <CardHeader>
                <CardTitle>Alerts that need attention</CardTitle>
                <CardDescription>The most serious first.</CardDescription>
              </CardHeader>
              <CardContent>
                {data.openAlerts.length === 0 ? (
                  <Empty>No open alerts. Everything checked looks fine.</Empty>
                ) : (
                  <ul className="divide-y divide-border">
                    {data.openAlerts.map((al) => (
                      <li key={al.id} className="flex items-center gap-3 py-3">
                        <AlertTriangle className={al.severity === 'Critical' ? 'h-4 w-4 shrink-0 text-destructive' : 'h-4 w-4 shrink-0 text-warning'} />
                        <span className="min-w-0 flex-1 truncate text-sm">{al.title}</span>
                        <SeverityBadge severity={al.severity} />
                        <span className="hidden w-24 shrink-0 text-right text-xs text-muted-foreground sm:block">{ago(al.createdAt)}</span>
                      </li>
                    ))}
                  </ul>
                )}
                <Button asChild variant="link" className="mt-2 px-0"><Link to="/alerts">All alerts <ArrowRight /></Link></Button>
              </CardContent>
            </Card>

            <Card>
              <CardHeader>
                <CardTitle>Compliance</CardTitle>
                <CardDescription>Self-assessment scores.</CardDescription>
              </CardHeader>
              <CardContent className="grid gap-4">
                {data.compliance.map((c) => (
                  <div key={c.framework}>
                    <div className="mb-1 flex justify-between text-sm">
                      <span>{frameworkName(c.framework)}</span>
                      <span className="font-medium">{c.percent == null ? 'Not started' : `${Math.round(c.percent)}%`}</span>
                    </div>
                    <div className="h-2 rounded-full bg-muted">
                      <div className="h-2 rounded-full bg-primary" style={{ width: `${c.percent ?? 0}%` }} />
                    </div>
                  </div>
                ))}
                <Button asChild variant="outline" size="sm"><Link to="/compliance">Update checklists</Link></Button>
              </CardContent>
            </Card>
          </div>}

          <div className="grid gap-6 lg:grid-cols-2">
            <Card>
              <CardHeader>
                <CardTitle className="flex items-center gap-2"><Building2 className="h-4 w-4 text-muted-foreground" /> Offices</CardTitle>
                <CardDescription>Checked by the office agent every 15 minutes.</CardDescription>
              </CardHeader>
              <CardContent>
                {data.offices.length === 0 ? (
                  <Empty>{a ? <>No office agent yet. <Link className="text-primary underline" to="/offices">Add your office</Link>.</> : 'Your IT approver has not added the office yet.'}</Empty>
                ) : (
                  <ul className="divide-y divide-border">
                    {data.offices.map((o) => (
                      <li key={o.id} className="flex items-center justify-between gap-3 py-3 text-sm">
                        <span className="min-w-0 truncate font-medium">{o.name}</span>
                        <span className="flex shrink-0 items-center gap-3">
                          <span className="text-xs text-muted-foreground">{o.lastSeenAt ? `seen ${ago(o.lastSeenAt)}` : ''}</span>
                          <VerdictBadge verdict={o.lastVerdict} online={o.lastSeenAt ? o.online : undefined} />
                        </span>
                      </li>
                    ))}
                  </ul>
                )}
              </CardContent>
            </Card>
            <Card>
              <CardHeader>
                <CardTitle className="flex items-center gap-2"><Globe className="h-4 w-4 text-muted-foreground" /> Websites and email</CardTitle>
                <CardDescription>Security checked every day.</CardDescription>
              </CardHeader>
              <CardContent>
                {data.sites.length === 0 ? (
                  <Empty>{a ? <>No website added. <Link className="text-primary underline" to="/sites">Add your domain</Link>.</> : 'No website is being checked yet.'}</Empty>
                ) : (
                  <ul className="divide-y divide-border">
                    {data.sites.map((s) => (
                      <li key={s.id} className="flex items-center justify-between gap-3 py-3 text-sm">
                        <span className="min-w-0 truncate font-medium">{s.domain}</span>
                        <span className="flex shrink-0 items-center gap-3">
                          <span className="text-xs text-muted-foreground">{s.lastScanAt ? ago(s.lastScanAt) : ''}</span>
                          <GradeBadge grade={s.lastGrade} />
                        </span>
                      </li>
                    ))}
                  </ul>
                )}
                {siteTrend.length > 0 && (
                  <div className="mt-4">
                    <p className="mb-1 text-xs text-muted-foreground">Average website score, last 30 days</p>
                    <Trend points={siteTrend} />
                  </div>
                )}
              </CardContent>
            </Card>
          </div>
        </div>
      )}
    </>
  )
}
