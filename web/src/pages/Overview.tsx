import { Link } from 'react-router-dom'
import { AlertTriangle, ArrowRight, Building2, Globe, LifeBuoy, Wrench } from 'lucide-react'
import { useApi } from '@/lib/hooks'
import { useAuth } from '@/lib/auth'
import { ago } from '@/lib/utils'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Button } from '@/components/ui/button'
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
          <Button asChild variant="accent">
            <Link to="/help"><LifeBuoy /> Ask IT</Link>
          </Button>
        }
      />
      <ErrorNote error={error} />
      {data && (
        <div className="grid gap-6">
          <div className="grid grid-cols-2 gap-4 lg:grid-cols-4">
            {a && <Stat label="Open alerts" value={data.openAlertCount} tone={data.openAlertCount > 0 ? 'warn' : 'good'} />}
            <Stat label="Open help requests" value={data.openHelpRequests} />
            {a && <Stat label="Fixes to approve" value={data.pendingApprovals} tone={data.pendingApprovals > 0 ? 'warn' : undefined} />}
            {a && <Stat label="Suspicious requests" value={data.suspiciousRequests30d} hint="Last 30 days" tone={data.suspiciousRequests30d > 0 ? 'bad' : 'good'} />}
          </div>

          {a && data.pendingApprovals > 0 && (
            <Card className="border-accent/50 bg-accent/5">
              <CardContent className="flex flex-wrap items-center justify-between gap-3 p-4">
                <p className="text-sm"><Wrench className="mr-2 inline h-4 w-4" />{data.pendingApprovals} fix request(s) are waiting for your approval.</p>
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
                      <li key={al.id} className="flex items-center gap-3 py-2.5">
                        <AlertTriangle className="h-4 w-4 shrink-0 text-warning" />
                        <span className="flex-1 text-sm">{al.title}</span>
                        <SeverityBadge severity={al.severity} />
                        <span className="w-20 text-right text-xs text-muted-foreground">{ago(al.createdAt)}</span>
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
              <CardHeader className="flex-row items-center justify-between">
                <CardTitle className="flex items-center gap-2"><Building2 className="h-4 w-4" /> Offices</CardTitle>
              </CardHeader>
              <CardContent>
                {data.offices.length === 0 ? (
                  <Empty>{a ? <>No office agent yet. <Link className="text-primary underline" to="/offices">Add your office</Link>.</> : 'Your IT approver has not added the office yet.'}</Empty>
                ) : (
                  <ul className="divide-y divide-border">
                    {data.offices.map((o) => (
                      <li key={o.id} className="flex items-center justify-between py-2.5 text-sm">
                        <span>{o.name}</span>
                        <span className="flex items-center gap-3">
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
                <CardTitle className="flex items-center gap-2"><Globe className="h-4 w-4" /> Websites and email</CardTitle>
              </CardHeader>
              <CardContent>
                {data.sites.length === 0 ? (
                  <Empty>{a ? <>No website added. <Link className="text-primary underline" to="/sites">Add your domain</Link>.</> : 'No website is being checked yet.'}</Empty>
                ) : (
                  <ul className="divide-y divide-border">
                    {data.sites.map((s) => (
                      <li key={s.id} className="flex items-center justify-between py-2.5 text-sm">
                        <span>{s.domain}</span>
                        <span className="flex items-center gap-3">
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
