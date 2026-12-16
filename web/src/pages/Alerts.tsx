import { useState } from 'react'
import { toast } from 'sonner'
import { CheckCircle2 } from 'lucide-react'
import { post } from '@/lib/api'
import { useApi } from '@/lib/hooks'
import { useAuth } from '@/lib/auth'
import { ago, fmtDate } from '@/lib/utils'
import type { Alert } from '@/lib/types'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Badge } from '@/components/ui/badge'
import { Tabs, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { Empty, ErrorNote, Loading, PageHeader, SeverityBadge, SeverityIcon } from '@/components/common'

export function AlertsPage() {
  const { me } = useAuth()
  const [tab, setTab] = useState('open')
  const alerts = useApi<Alert[]>(`/api/org/alerts?open=${tab === 'open'}`)

  async function resolve(a: Alert) {
    try {
      await post(`/api/org/alerts/${a.id}/resolve`)
      toast.success('Marked as resolved.')
      void alerts.reload()
    } catch (e) {
      toast.error((e as Error).message)
    }
  }

  return (
    <>
      <PageHeader title="Alerts" description="Raised by website checks, the office agent, the help desk and sign-in monitoring. Email and WhatsApp copies go to the contacts in Settings." />
      <Tabs value={tab} onValueChange={setTab} className="mb-4">
        <TabsList>
          <TabsTrigger value="open">Open</TabsTrigger>
          <TabsTrigger value="all">All</TabsTrigger>
        </TabsList>
      </Tabs>
      <ErrorNote error={alerts.error} />
      {alerts.loading && !alerts.data ? <Loading /> : alerts.data?.length === 0 ? <Empty>No alerts here.</Empty> : (
        <Card className="overflow-hidden">
          <ul className="divide-y divide-border">
            {alerts.data?.map((a) => (
              <li key={a.id} className={`flex items-start gap-4 px-5 py-4 ${a.severity === 'Critical' && !a.resolvedAt ? 'bg-destructive/5' : ''}`}>
                <SeverityIcon severity={a.severity} />
                <div className="min-w-0 flex-1">
                  <div className="flex flex-wrap items-center gap-2">
                    <p className="font-medium text-foreground">{a.title}</p>
                    <SeverityBadge severity={a.severity} />
                    {a.resolvedAt && <Badge variant="outline">Resolved</Badge>}
                  </div>
                  {a.detail && <p className="mt-1 whitespace-pre-line text-sm text-muted-foreground">{a.detail}</p>}
                  <p className="mt-1.5 text-xs text-muted-foreground" title={fmtDate(a.createdAt)}>
                    {ago(a.createdAt)}{a.resolvedAt ? ` · resolved by ${a.resolvedBy ?? 'the system'} ${ago(a.resolvedAt)}` : ''}
                  </p>
                </div>
                {!a.resolvedAt && me?.isApprover && (
                  <Button size="sm" variant="outline" className="shrink-0" onClick={() => resolve(a)}><CheckCircle2 /> Resolve</Button>
                )}
              </li>
            ))}
          </ul>
        </Card>
      )}
    </>
  )
}
