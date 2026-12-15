import { toast } from 'sonner'
import { put } from '@/lib/api'
import { useApi } from '@/lib/hooks'
import { fmtDate } from '@/lib/utils'
import { Card, CardContent } from '@/components/ui/card'
import { NativeSelect } from '@/components/ui/input'
import { Badge } from '@/components/ui/badge'
import { Table, TBody, TD, TH, THead, TR } from '@/components/ui/table'
import { Empty, ErrorNote, Loading, PageHeader, Stat } from '@/components/common'

interface Client {
  id: string; name: string; sector: string; staffCount: number; plan: string; requestedPlan?: string; status: string; trialEndsAt: string; createdAt: string
  monthlyUsd: number; users: number; sites: number; worstSiteScore?: number; offices: number; officesOffline: number; openAlerts: number; criticalAlerts: number
}

export function ProviderPage() {
  const { data, error, loading, reload } = useApi<Client[]>('/api/admin/clients')

  async function update(c: Client, body: Record<string, string>) {
    try {
      await put(`/api/admin/clients/${c.id}/subscription`, body)
      toast.success(`${c.name} updated.`)
      void reload()
    } catch (e) {
      toast.error((e as Error).message)
    }
  }

  const list = data ?? []
  const mrr = list.filter((c) => c.status === 'Active').reduce((s, c) => s + c.monthlyUsd, 0)
  return (
    <>
      <PageHeader title="Provider console" description="All client practices you look after. Only provider staff listed in the server settings can see this page." />
      <ErrorNote error={error} />
      <div className="mb-6 grid grid-cols-2 gap-4 lg:grid-cols-4">
        <Stat label="Clients" value={list.length} />
        <Stat label="On trial" value={list.filter((c) => c.status === 'Trial').length} />
        <Stat label="Monthly revenue (active)" value={`$${mrr}`} />
        <Stat label="Critical alerts" value={list.reduce((s, c) => s + c.criticalAlerts, 0)} tone={list.some((c) => c.criticalAlerts) ? 'bad' : 'good'} />
      </div>
      <Card>
        <CardContent className="pt-5">
          {loading && !data ? <Loading /> : list.length === 0 ? <Empty>No clients yet.</Empty> : (
            <Table>
              <THead><TR><TH>Practice</TH><TH>Plan</TH><TH>Status</TH><TH>Health</TH><TH>Since</TH></TR></THead>
              <TBody>
                {list.map((c) => (
                  <TR key={c.id}>
                    <TD>
                      <p className="font-medium">{c.name}</p>
                      <p className="text-xs text-muted-foreground">{c.sector} · {c.users} users</p>
                    </TD>
                    <TD>
                      <NativeSelect className="h-8 w-32" value={c.plan} onChange={(e) => update(c, { plan: e.target.value })} aria-label={`Plan for ${c.name}`}>
                        {['Starter', 'Practice', 'Group'].map((p) => <option key={p}>{p}</option>)}
                      </NativeSelect>
                      {c.requestedPlan && <Badge variant="accent" className="mt-1">Wants {c.requestedPlan}</Badge>}
                    </TD>
                    <TD>
                      <NativeSelect className="h-8 w-32" value={c.status} onChange={(e) => update(c, { status: e.target.value })} aria-label={`Status for ${c.name}`}>
                        {['Trial', 'Active', 'PastDue', 'Cancelled'].map((s) => <option key={s}>{s}</option>)}
                      </NativeSelect>
                      {c.status === 'Trial' && <p className="mt-1 text-xs text-muted-foreground">ends {fmtDate(c.trialEndsAt)}</p>}
                    </TD>
                    <TD className="text-xs">
                      <p>{c.openAlerts} open alerts{c.criticalAlerts ? `, ${c.criticalAlerts} critical` : ''}</p>
                      <p className="text-muted-foreground">{c.offices - c.officesOffline}/{c.offices} offices online · {c.sites} sites{c.worstSiteScore != null ? `, lowest ${c.worstSiteScore}` : ''}</p>
                    </TD>
                    <TD className="text-xs text-muted-foreground">{fmtDate(c.createdAt)}</TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          )}
        </CardContent>
      </Card>
    </>
  )
}
