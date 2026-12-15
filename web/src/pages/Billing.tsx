import { toast } from 'sonner'
import { Check, Info } from 'lucide-react'
import { post } from '@/lib/api'
import { useApi } from '@/lib/hooks'
import { fmtDate } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Badge } from '@/components/ui/badge'
import { Loading, PageHeader } from '@/components/common'

interface Plan { tier: string; name: string; monthlyUsd: number; maxSites: number; maxOffices: number; maxUsers: number; whatsAppAlerts: boolean; bestFor: string }
interface Billing { current: Plan; requested?: string; status: string; trialEndsAt: string; setupFeeUsd: number; plans: Plan[]; note: string }

export function BillingPage() {
  const { data, reload } = useApi<Billing>('/api/org/billing')
  if (!data) return <Loading />

  async function request(tier: string) {
    try {
      await post('/api/org/billing/request-plan', { plan: tier })
      toast.success('Request recorded. Your provider will confirm it.')
      void reload()
    } catch (e) {
      toast.error((e as Error).message)
    }
  }

  return (
    <>
      <PageHeader title="Plan and billing" description={`You are on ${data.current.name}. Status: ${data.status}${data.status === 'Trial' ? `, until ${fmtDate(data.trialEndsAt)}` : ''}.`} />
      <div className="mb-6 flex gap-3 rounded-xl border border-border bg-card p-4 text-sm">
        <Info className="h-5 w-5 shrink-0 text-primary" />
        <p>{data.note} One-off setup: ${data.setupFeeUsd}.</p>
      </div>
      <div className="grid gap-4 md:grid-cols-3">
        {data.plans.map((p) => {
          const current = p.tier === data.current.tier
          const requested = p.tier === data.requested
          return (
            <Card key={p.tier} className={current ? 'border-primary ring-1 ring-primary' : undefined}>
              <CardHeader>
                <CardTitle className="flex items-center justify-between">{p.name} {current && <Badge>Current</Badge>}{requested && <Badge variant="accent">Requested</Badge>}</CardTitle>
                <CardDescription>{p.bestFor}</CardDescription>
              </CardHeader>
              <CardContent className="grid gap-4">
                <p><span className="text-3xl font-semibold">${p.monthlyUsd}</span><span className="text-sm text-muted-foreground"> / month</span></p>
                <ul className="grid gap-2 text-sm">
                  {[`${p.maxSites} website(s)`, `${p.maxOffices} office agent(s)`, `${p.maxUsers} staff accounts`, p.whatsAppAlerts ? 'WhatsApp alerts' : 'Email alerts', 'Quarterly report'].map((f) => (
                    <li key={f} className="flex gap-2"><Check className="h-4 w-4 text-success" /> {f}</li>
                  ))}
                </ul>
                {!current && <Button variant={requested ? 'outline' : 'default'} disabled={requested} onClick={() => request(p.tier)}>{requested ? 'Requested' : `Ask for ${p.name}`}</Button>}
              </CardContent>
            </Card>
          )
        })}
      </div>
    </>
  )
}
