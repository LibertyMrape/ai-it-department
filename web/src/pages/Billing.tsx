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

const plural = (n: number, word: string) => `${n} ${word}${n === 1 ? '' : 's'}`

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
      <div className="mb-6 flex items-start gap-3 rounded-xl border border-border bg-card p-4 text-sm shadow-sm">
        <Info className="h-5 w-5 shrink-0 text-primary" />
        <p>{data.note} One-off setup: ${data.setupFeeUsd}.</p>
      </div>
      <div className="grid gap-4 md:grid-cols-3">
        {data.plans.map((p) => {
          const current = p.tier === data.current.tier
          const requested = p.tier === data.requested
          return (
            <Card key={p.tier} className={`flex flex-col ${current ? 'border-primary ring-1 ring-primary' : ''}`}>
              <CardHeader>
                <div className="flex h-6 items-center justify-between gap-2">
                  <CardTitle>{p.name}</CardTitle>
                  {current ? <Badge>Current plan</Badge> : requested ? <Badge variant="accent">Requested</Badge> : null}
                </div>
                <CardDescription className="min-h-10">{p.bestFor}</CardDescription>
              </CardHeader>
              <CardContent className="flex flex-1 flex-col gap-5">
                <p className="flex items-baseline gap-1"><span className="text-4xl font-semibold tracking-tight tabular-nums">${p.monthlyUsd}</span><span className="text-sm text-muted-foreground">per month</span></p>
                <ul className="grid gap-2.5 border-t border-border pt-5 text-sm">
                  {[plural(p.maxSites, 'website'), plural(p.maxOffices, 'office agent'), plural(p.maxUsers, 'staff account'), p.whatsAppAlerts ? 'Email and WhatsApp alerts' : 'Email alerts', 'AI assistant and AI help desk', 'Quarterly report'].map((f) => (
                    <li key={f} className="flex items-center gap-2"><Check className="h-4 w-4 shrink-0 text-success" /> {f}</li>
                  ))}
                </ul>
                <div className="mt-auto pt-2">
                  {current ? (
                    <Button className="w-full" variant="outline" disabled>Your current plan</Button>
                  ) : (
                    <Button className="w-full" variant={requested ? 'outline' : 'default'} disabled={requested} onClick={() => request(p.tier)}>{requested ? 'Requested' : `Ask for ${p.name}`}</Button>
                  )}
                </div>
              </CardContent>
            </Card>
          )
        })}
      </div>
    </>
  )
}
