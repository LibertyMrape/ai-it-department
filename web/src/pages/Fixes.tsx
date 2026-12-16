import { useState } from 'react'
import { toast } from 'sonner'
import { Check, KeyRound, RotateCcw, ShieldCheck, Undo2, X } from 'lucide-react'
import { post } from '@/lib/api'
import { useApi } from '@/lib/hooks'
import { useAuth } from '@/lib/auth'
import { ago } from '@/lib/utils'
import type { FixDef, FixJob, Office } from '@/lib/types'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { NativeSelect, Input } from '@/components/ui/input'
import { Badge } from '@/components/ui/badge'
import { Table, TBody, TD, TH, THead, TR } from '@/components/ui/table'
import { Empty, ErrorNote, FixStatusBadge, Loading, PageHeader } from '@/components/common'

export function FixesPage() {
  const { me } = useAuth()
  const approver = !!me?.isApprover
  const catalogue = useApi<FixDef[]>('/api/org/fixes/catalogue')
  const offices = useApi<Office[]>('/api/org/offices')
  const jobs = useApi<FixJob[]>('/api/org/fixes')
  const [officeId, setOfficeId] = useState('')
  const [reason, setReason] = useState('')
  const office = offices.data?.find((o) => o.id === (officeId || offices.data?.[0]?.id))

  async function act(path: string, ok: string) {
    try {
      await post(path)
      toast.success(ok)
      void jobs.reload()
    } catch (e) {
      toast.error((e as Error).message)
    }
  }

  async function request(fix: FixDef) {
    if (!office) return
    try {
      const job = await post<FixJob>('/api/org/fixes', { officeId: office.id, fixId: fix.id, reason: reason || null })
      toast.success(job.status === 'AwaitingApproval' ? 'Sent to your IT approver for a yes.' : 'Queued. The office agent runs it within a minute.')
      setReason('')
      void jobs.reload()
    } catch (e) {
      toast.error((e as Error).message)
    }
  }

  const pending = (jobs.data ?? []).filter((j) => j.status === 'AwaitingApproval')
  // Until an office agent reports what its computer supports, show each fix once (some have a variant per operating system).
  const available = (catalogue.data ?? []).filter((f, i, all) =>
    office && office.supportedFixes.length > 0 ? office.supportedFixes.includes(f.id) : all.findIndex((x) => x.title === f.title) === i)

  return (
    <>
      <PageHeader
        title={approver ? 'Fixes and approvals' : 'Fix a problem'}
        description="Safe, pre-approved fixes that run on the office computer through the monitoring agent. No one types or shares an admin password."
      />
      <div className="mb-6 flex items-start gap-3 rounded-xl border border-primary/20 bg-primary/5 p-4 text-sm">
        <KeyRound className="mt-0.5 h-5 w-5 shrink-0 text-primary" />
        <p>
          Fixes that need admin rights run under the agent's own service account, which your IT admin set up once. They only run after your
          practice's IT approver says yes, and every step is written to the audit log.
        </p>
      </div>

      {approver && pending.length > 0 && (
        <Card className="mb-6 border-accent/50">
          <CardHeader>
            <CardTitle>Waiting for your approval</CardTitle>
            <CardDescription>A request expires if nobody decides in time, and the person can ask again.</CardDescription>
          </CardHeader>
          <CardContent className="grid gap-3">
            {pending.map((j) => (
              <div key={j.id} className="flex flex-wrap items-center gap-3 rounded-lg border border-border p-3">
                <div className="min-w-0 flex-1">
                  <p className="font-medium">{j.title} <span className="font-normal text-muted-foreground">on {j.officeName}</span></p>
                  <p className="text-xs text-muted-foreground">Asked by {j.requestedByName} {ago(j.createdAt)}{j.reason ? ` · "${j.reason}"` : ''}</p>
                </div>
                <Button size="sm" onClick={() => act(`/api/org/fixes/${j.id}/approve`, 'Approved. The agent runs it shortly.')}><Check /> Approve</Button>
                <Button size="sm" variant="outline" onClick={() => act(`/api/org/fixes/${j.id}/reject`, 'Rejected.')}><X /> Reject</Button>
              </div>
            ))}
          </CardContent>
        </Card>
      )}

      <Card className="mb-6">
        <CardHeader>
          <CardTitle>Available fixes</CardTitle>
          <CardDescription>Choose the office, then the fix.</CardDescription>
        </CardHeader>
        <CardContent>
          <ErrorNote error={catalogue.error ?? offices.error} />
          {offices.data?.length === 0 ? (
            <Empty>Fixes run through the office agent. {approver ? 'Add your office under Offices first.' : 'Ask your IT approver to set it up.'}</Empty>
          ) : (
            <>
              <div className="mb-4 grid gap-3 sm:grid-cols-2">
                <NativeSelect value={office?.id ?? ''} onChange={(e) => setOfficeId(e.target.value)} aria-label="Office">
                  {offices.data?.map((o) => <option key={o.id} value={o.id}>{o.name}{o.online ? '' : ' (offline)'}</option>)}
                </NativeSelect>
                <Input placeholder="What's happening? (optional)" value={reason} onChange={(e) => setReason(e.target.value)} maxLength={300} />
              </div>
              <div className="grid gap-4 md:grid-cols-2 xl:grid-cols-3">
                {available.map((f) => {
                  const suggested = office?.suggestedFixes.includes(f.id)
                  return (
                    <div key={f.id} className={`flex flex-col rounded-lg border bg-card ${suggested ? 'border-accent ring-1 ring-accent/30' : 'border-border'}`}>
                      <div className="flex flex-1 flex-col gap-3 p-4">
                        <div className="space-y-2">
                          <p className="font-semibold leading-snug text-foreground">{f.title}</p>
                          <div className="flex flex-wrap gap-1.5">
                            {suggested && <Badge variant="accent">Suggested</Badge>}
                            {f.needsApproval ? <Badge variant="warning"><ShieldCheck className="h-3 w-3" /> Needs approval</Badge> : <Badge variant="success">Safe to run</Badge>}
                            {f.reversible && <Badge variant="outline"><RotateCcw className="h-3 w-3" /> Can undo</Badge>}
                          </div>
                        </div>
                        <dl className="grid gap-2 text-sm">
                          <div><dt className="font-medium text-foreground">When to use it</dt><dd className="text-muted-foreground">{f.problem}</dd></div>
                          <div><dt className="font-medium text-foreground">What it does</dt><dd className="text-muted-foreground">{f.whatItDoes}</dd></div>
                        </dl>
                        {f.rebootRequired && <p className="text-xs text-warning">May need a restart afterwards.</p>}
                      </div>
                      <div className="flex items-center justify-end border-t border-border px-4 py-3">
                        <Button size="sm" variant={f.needsApproval && !approver ? 'outline' : 'default'} onClick={() => request(f)}>
                          {f.needsApproval && !approver ? 'Ask for approval' : 'Run fix'}
                        </Button>
                      </div>
                    </div>
                  )
                })}
              </div>
            </>
          )}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle>{approver ? 'Fix history' : 'Your fix requests'}</CardTitle>
        </CardHeader>
        <CardContent>
          {jobs.loading && !jobs.data ? (
            <Loading />
          ) : jobs.data?.length === 0 ? (
            <Empty>No fixes yet.</Empty>
          ) : (
            <Table>
              <THead>
                <TR><TH>Fix</TH><TH>Office</TH><TH>Asked by</TH><TH>Status</TH><TH>Result</TH><TH /></TR>
              </THead>
              <TBody>
                {jobs.data?.map((j) => (
                  <TR key={j.id}>
                    <TD className="font-medium">{j.title}</TD>
                    <TD>{j.officeName}</TD>
                    <TD>{j.requestedByName}<div className="text-xs text-muted-foreground">{ago(j.createdAt)}</div></TD>
                    <TD><FixStatusBadge status={j.status} />{j.decidedByName && <div className="text-xs text-muted-foreground">by {j.decidedByName}</div>}</TD>
                    <TD className="max-w-xs text-xs text-muted-foreground">{j.resultMessage}</TD>
                    <TD className="text-right">
                      {(j.status === 'AwaitingApproval' || j.status === 'Queued') && (
                        <Button size="sm" variant="ghost" onClick={() => act(`/api/org/fixes/${j.id}/cancel`, 'Cancelled.')}>Cancel</Button>
                      )}
                      {approver && j.canUndo && (
                        <Button size="sm" variant="ghost" onClick={() => act(`/api/org/fixes/${j.id}/undo`, 'Undo queued.')}><Undo2 /> Undo</Button>
                      )}
                    </TD>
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
