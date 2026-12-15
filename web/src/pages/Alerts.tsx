import { useState } from 'react'
import { toast } from 'sonner'
import { CheckCircle2 } from 'lucide-react'
import { post } from '@/lib/api'
import { useApi } from '@/lib/hooks'
import { useAuth } from '@/lib/auth'
import { ago, fmtDate } from '@/lib/utils'
import type { Alert } from '@/lib/types'
import { Button } from '@/components/ui/button'
import { Card, CardContent } from '@/components/ui/card'
import { Tabs, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { Empty, ErrorNote, Loading, PageHeader, SeverityBadge } from '@/components/common'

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
        <div className="grid gap-3">
          {alerts.data?.map((a) => (
            <Card key={a.id} className={a.severity === 'Critical' && !a.resolvedAt ? 'border-destructive/40' : undefined}>
              <CardContent className="flex flex-wrap items-start gap-3 p-4">
                <SeverityBadge severity={a.severity} />
                <div className="min-w-0 flex-1">
                  <p className="font-medium">{a.title}</p>
                  {a.detail && <p className="mt-1 whitespace-pre-line text-sm text-muted-foreground">{a.detail}</p>}
                  <p className="mt-1 text-xs text-muted-foreground" title={fmtDate(a.createdAt)}>
                    {ago(a.createdAt)}{a.resolvedAt ? ` · resolved by ${a.resolvedBy ?? 'the system'} ${ago(a.resolvedAt)}` : ''}
                  </p>
                </div>
                {!a.resolvedAt && me?.isApprover && (
                  <Button size="sm" variant="outline" onClick={() => resolve(a)}><CheckCircle2 /> Resolve</Button>
                )}
              </CardContent>
            </Card>
          ))}
        </div>
      )}
    </>
  )
}
