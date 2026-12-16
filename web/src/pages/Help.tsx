import { useState, type FormEvent } from 'react'
import { toast } from 'sonner'
import { Flag, Send, ShieldAlert, Sparkles } from 'lucide-react'
import { post } from '@/lib/api'
import { useApi } from '@/lib/hooks'
import { useAuth } from '@/lib/auth'
import { ago } from '@/lib/utils'
import type { FixDef, HelpReq, Office } from '@/lib/types'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { NativeSelect, Textarea } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Badge } from '@/components/ui/badge'
import { Switch } from '@/components/ui/switch'
import { Empty, ErrorNote, Loading, PageHeader } from '@/components/common'

function RequestCard({ r, approver, catalogue, onChange }: { r: HelpReq; approver: boolean; catalogue: FixDef[]; onChange: () => void }) {
  const [reply, setReply] = useState('')
  const [busy, setBusy] = useState(false)
  const fixes = r.suggestedFixes.map((id) => catalogue.find((c) => c.id === id)).filter(Boolean) as FixDef[]

  async function requestFix(fixId: string) {
    if (!r.officeId) {
      toast.error('Choose your office when you ask, so the fix knows which computer to run on.')
      return
    }
    try {
      const job = await post<{ status: string }>('/api/org/fixes', { officeId: r.officeId, fixId, reason: `From help request: ${r.message.slice(0, 120)}` })
      toast.success(job.status === 'AwaitingApproval' ? 'Sent to your IT approver for a yes.' : 'Fix queued. The office agent runs it within a minute.')
    } catch (e) {
      toast.error((e as Error).message)
    }
  }

  async function respond(close: boolean) {
    setBusy(true)
    try {
      await post(`/api/org/help/${r.id}/respond`, { response: reply || null, close })
      setReply('')
      toast.success(close ? 'Request closed.' : 'Reply sent.')
      onChange()
    } catch (e) {
      toast.error((e as Error).message)
    } finally {
      setBusy(false)
    }
  }

  return (
    <Card className={r.suspicious ? 'border-destructive/40' : undefined}>
      <CardContent className="grid gap-3 p-5">
        <div className="flex flex-wrap items-center gap-2">
          <Badge variant="secondary">{r.topicName}</Badge>
          <Badge variant={r.status === 'Open' ? 'accent' : r.status === 'Answered' ? 'success' : 'outline'}>{r.status}</Badge>
          {r.suspicious && <Badge variant="destructive"><Flag className="h-3 w-3" /> Suspicious repeat</Badge>}
          <span className="ml-auto text-xs text-muted-foreground">{approver ? `${r.userName} · ` : ''}{ago(r.createdAt)}</span>
        </div>
        <p className="text-sm font-medium leading-relaxed">{r.message}</p>
        <div className={r.aiAnswered ? 'rounded-lg border border-accent/20 bg-accent/5 p-4 text-sm' : 'rounded-lg bg-muted/60 p-4 text-sm'}>
          <p className="mb-1.5 flex items-center gap-1.5 text-xs font-semibold text-muted-foreground">
            {r.aiAnswered ? <><Sparkles className="h-3.5 w-3.5 text-accent" /> <span className="text-accent">AI answer</span></> : 'Standard answer'}
          </p>
          <p className="whitespace-pre-line leading-relaxed">{r.autoReply}</p>
          {fixes.length > 0 && (
            <div className="mt-3 flex flex-wrap gap-2">
              {fixes.map((f) => (
                <Button key={f.id} size="sm" variant="outline" onClick={() => requestFix(f.id)}>
                  Run: {f.title}
                  {f.needsApproval && <span className="text-xs text-muted-foreground">(needs approval)</span>}
                </Button>
              ))}
            </div>
          )}
        </div>
        {r.response && (
          <div className="rounded-lg border border-border p-3 text-sm">
            <p className="mb-1 text-xs font-medium text-muted-foreground">Reply from {r.respondedByName}</p>
            <p className="whitespace-pre-line">{r.response}</p>
          </div>
        )}
        {approver && r.status !== 'Closed' && (
          <div className="grid gap-2">
            <Textarea placeholder="Reply to this person…" value={reply} onChange={(e) => setReply(e.target.value)} maxLength={2000} />
            <div className="flex gap-2">
              <Button size="sm" disabled={busy || !reply.trim()} onClick={() => respond(false)}><Send /> Reply</Button>
              <Button size="sm" variant="outline" disabled={busy} onClick={() => respond(true)}>{reply.trim() ? 'Reply and close' : 'Close'}</Button>
            </div>
          </div>
        )}
      </CardContent>
    </Card>
  )
}

export function HelpPage() {
  const { me } = useAuth()
  const approver = !!me?.isApprover
  const [onlySuspicious, setOnlySuspicious] = useState(false)
  const list = useApi<HelpReq[]>(`/api/org/help${onlySuspicious ? '?suspicious=true' : ''}`)
  const offices = useApi<Office[]>('/api/org/offices')
  const catalogue = useApi<FixDef[]>('/api/org/fixes/catalogue')
  const [message, setMessage] = useState('')
  const [officeId, setOfficeId] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function ask(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await post('/api/org/help', { message, officeId: officeId || null })
      setMessage('')
      void list.reload()
    } catch (err) {
      setError((err as Error).message)
    } finally {
      setBusy(false)
    }
  }

  return (
    <>
      <PageHeader title={approver ? 'Help desk' : 'Ask IT'} description={me?.ai.enabled
          ? 'Describe the problem in your own words. The AI answers straight away, and your IT approver sees every request.'
          : 'Describe the problem in your own words. You get an answer straight away, and your IT approver sees every request.'} />
      <div className="grid gap-6 lg:grid-cols-[2fr_3fr]">
        <Card className="h-fit">
          <CardHeader>
            <CardTitle>New request</CardTitle>
            <CardDescription>
              <ShieldAlert className="mr-1 inline h-4 w-4 text-primary" />
              Never type a password here. IT will never ask for it.
            </CardDescription>
          </CardHeader>
          <CardContent>
            <ErrorNote error={error} />
            <form onSubmit={ask} className="grid gap-4">
              <Field label="What's wrong?">
                <Textarea required minLength={5} maxLength={2000} rows={5} value={message} onChange={(e) => setMessage(e.target.value)} placeholder="For example: the reception printer says offline" />
              </Field>
              {(offices.data?.length ?? 0) > 0 && (
                <Field label="Which office?" hint="Lets us offer one-click fixes for that office.">
                  <NativeSelect value={officeId} onChange={(e) => setOfficeId(e.target.value)}>
                    <option value="">Not sure</option>
                    {offices.data!.map((o) => <option key={o.id} value={o.id}>{o.name}</option>)}
                  </NativeSelect>
                </Field>
              )}
              <Button type="submit" disabled={busy}>{busy ? (me?.ai.enabled ? 'Getting an answer…' : 'Sending…') : 'Send to IT'}</Button>
            </form>
          </CardContent>
        </Card>
        <div className="grid h-fit gap-4">
          <div className="flex min-h-8 items-center justify-between">
            <h2 className="text-sm font-semibold uppercase tracking-wide text-muted-foreground">{approver ? 'All requests' : 'Your requests'}</h2>
            {approver && (
              <label className="flex items-center gap-2 text-sm">
                <Switch checked={onlySuspicious} onCheckedChange={setOnlySuspicious} /> Only suspicious
              </label>
            )}
          </div>
          <ErrorNote error={list.error} />
          {list.loading && !list.data ? <Loading /> : list.data?.length === 0 ? <Empty>No requests yet.</Empty> : null}
          {list.data?.map((r) => (
            <RequestCard key={r.id} r={r} approver={approver} catalogue={catalogue.data ?? []} onChange={list.reload} />
          ))}
        </div>
      </div>
    </>
  )
}
