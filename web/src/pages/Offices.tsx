import { useState, type FormEvent } from 'react'
import { toast } from 'sonner'
import { Copy, KeyRound, Monitor, Plus, RefreshCw, Trash2 } from 'lucide-react'
import { del, post } from '@/lib/api'
import { useApi } from '@/lib/hooks'
import { ago } from '@/lib/utils'
import type { Office } from '@/lib/types'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from '@/components/ui/dialog'
import { Empty, ErrorNote, Loading, PageHeader, VerdictBadge } from '@/components/common'

interface TokenResponse { id: string; name: string; token: string; tokenNote: string; installWindows: string; installLinux: string; serviceNote: string }

function CopyBlock({ label, text }: { label: string; text: string }) {
  return (
    <div className="grid gap-1">
      <p className="text-xs font-medium text-muted-foreground">{label}</p>
      <div className="flex items-start gap-2 rounded-lg bg-sidebar p-3 font-mono text-xs text-white">
        <code className="flex-1 break-all">{text}</code>
        <button
          className="text-white/70 hover:text-white"
          aria-label={`Copy ${label}`}
          onClick={() => {
            void navigator.clipboard.writeText(text)
            toast.success('Copied')
          }}
        >
          <Copy className="h-4 w-4" />
        </button>
      </div>
    </div>
  )
}

export function OfficesPage() {
  const offices = useApi<Office[]>('/api/org/offices')
  const [name, setName] = useState('')
  const [speed, setSpeed] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [token, setToken] = useState<TokenResponse | null>(null)

  async function add(e: FormEvent) {
    e.preventDefault()
    setError(null)
    try {
      setToken(await post<TokenResponse>('/api/org/offices', { name, expectedDownMbps: speed ? Number(speed) : null }))
      setName('')
      setSpeed('')
      void offices.reload()
    } catch (err) {
      setError((err as Error).message)
    }
  }

  async function rotate(o: Office) {
    if (!confirm(`Make a new key for ${o.name}? The agent stops reporting until you give it the new key.`)) return
    try {
      setToken(await post<TokenResponse>(`/api/org/offices/${o.id}/rotate-token`))
    } catch (err) {
      toast.error((err as Error).message)
    }
  }

  async function remove(o: Office) {
    if (!confirm(`Remove ${o.name}? Its key stops working at once and any waiting fixes are cancelled.`)) return
    try {
      await del(`/api/org/offices/${o.id}`)
      void offices.reload()
    } catch (err) {
      toast.error((err as Error).message)
    }
  }

  return (
    <>
      <PageHeader title="Offices and agents" description="A small agent on one office computer checks the internet, network, disk, antivirus and clock every 15 minutes, and runs approved fixes." />
      <Card className="mb-6">
        <CardHeader><CardTitle>Add an office</CardTitle></CardHeader>
        <CardContent>
          <ErrorNote error={error} />
          <form onSubmit={add} className="grid gap-3 sm:grid-cols-[2fr_1fr_auto] sm:items-end">
            <Field label="Office name"><Input required value={name} onChange={(e) => setName(e.target.value)} placeholder="Avondale branch" /></Field>
            <Field label="Paid internet speed (Mbps)"><Input type="number" min={0.1} step="0.1" value={speed} onChange={(e) => setSpeed(e.target.value)} placeholder="20" /></Field>
            <Button type="submit"><Plus /> Add office</Button>
          </form>
        </CardContent>
      </Card>

      {offices.loading && !offices.data ? <Loading /> : offices.data?.length === 0 ? <Empty>No offices yet.</Empty> : (
        <div className="grid gap-4 md:grid-cols-2">
          {offices.data?.map((o) => (
            <Card key={o.id}>
              <CardHeader className="flex-row items-start justify-between gap-3">
                <div className="min-w-0 space-y-1.5">
                  <CardTitle className="flex items-center gap-2"><Monitor className="h-4 w-4" /> {o.name}</CardTitle>
                  <CardDescription>{o.hostname ? `${o.hostname} · ${o.os ?? ''}` : `Key ending …${o.tokenHint}`}</CardDescription>
                </div>
                <VerdictBadge verdict={o.lastVerdict} online={o.lastSeenAt ? o.online : undefined} />
              </CardHeader>
              <CardContent className="grid gap-4 text-sm">
                <p className="text-muted-foreground">
                  {o.lastSummary ?? (o.lastSeenAt ? `The office agent is reporting. Its latest check found the office ${(o.lastVerdict ?? 'checked').toLowerCase()}.` : 'The agent has not reported yet. Run the install command on an office computer.')}
                </p>
                <dl className="grid grid-cols-3 divide-x divide-border rounded-lg border border-border bg-muted/30 text-center">
                  <div className="px-2 py-2.5"><dt className="text-xs text-muted-foreground">Last report</dt><dd className="mt-0.5 font-medium">{o.lastSeenAt ? ago(o.lastSeenAt) : 'Never'}</dd></div>
                  <div className="px-2 py-2.5"><dt className="text-xs text-muted-foreground">Agent version</dt><dd className="mt-0.5 font-medium">{o.agentVersion ?? '—'}</dd></div>
                  <div className="px-2 py-2.5"><dt className="text-xs text-muted-foreground">Fixes ready</dt><dd className="mt-0.5 font-medium">{o.supportedFixes.length}</dd></div>
                </dl>
                <div className="flex flex-wrap items-center gap-2 border-t border-border pt-4">
                  {o.lastCheckId && <Button asChild size="sm" variant="outline"><a href={`/api/org/checks/${o.lastCheckId}/report`} target="_blank" rel="noopener noreferrer">Latest report</a></Button>}
                  <Button size="sm" variant="outline" onClick={() => rotate(o)}><RefreshCw /> New key</Button>
                  <Button size="sm" variant="ghost" className="ml-auto text-muted-foreground hover:text-destructive" onClick={() => remove(o)}><Trash2 /> Remove</Button>
                </div>
              </CardContent>
            </Card>
          ))}
        </div>
      )}

      <Dialog open={!!token} onOpenChange={(v) => !v && setToken(null)}>
        <DialogContent className="max-w-2xl">
          <DialogHeader>
            <DialogTitle className="flex items-center gap-2"><KeyRound className="h-5 w-5 text-primary" /> Agent key for {token?.name}</DialogTitle>
            <DialogDescription>{token?.tokenNote}</DialogDescription>
          </DialogHeader>
          {token && (
            <div className="grid gap-4">
              <CopyBlock label="Key" text={token.token} />
              <CopyBlock label="Windows (PowerShell)" text={token.installWindows} />
              <CopyBlock label="Linux or macOS" text={token.installLinux} />
              <p className="rounded-lg bg-muted p-3 text-xs">{token.serviceNote}</p>
            </div>
          )}
        </DialogContent>
      </Dialog>
    </>
  )
}
