import { Fragment, useState, type FormEvent } from 'react'
import { toast } from 'sonner'
import { ChevronRight, ExternalLink, Play, Plus, Trash2 } from 'lucide-react'
import { del, post } from '@/lib/api'
import { useApi } from '@/lib/hooks'
import { ago } from '@/lib/utils'
import type { Site } from '@/lib/types'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Input, NativeSelect } from '@/components/ui/input'
import { Table, TBody, TD, TH, THead, TR } from '@/components/ui/table'
import { Empty, ErrorNote, GradeBadge, Loading, PageHeader } from '@/components/common'

interface Run { id: string; score?: number; grade?: string; summary: string; source: string; createdAt: string }

function History({ site }: { site: Site }) {
  const { data } = useApi<Run[]>(`/api/org/sites/${site.id}/history`)
  if (!data) return <Loading />
  if (data.length === 0) return <p className="p-3 text-sm text-muted-foreground">No checks yet.</p>
  return (
    <ul className="divide-y divide-border">
      {data.slice(0, 10).map((r) => (
        <li key={r.id} className="flex items-center gap-3 px-3 py-2 text-sm">
          <GradeBadge grade={r.grade} />
          <span className="flex-1 truncate text-muted-foreground">{r.summary}</span>
          <span className="text-xs text-muted-foreground">{ago(r.createdAt)}</span>
          <a className="text-primary" href={`/api/org/checks/${r.id}/report`} target="_blank" rel="noopener noreferrer" aria-label="Open report"><ExternalLink className="h-4 w-4" /></a>
        </li>
      ))}
    </ul>
  )
}

export function SitesPage() {
  const sites = useApi<Site[]>('/api/org/sites')
  const [domain, setDomain] = useState('')
  const [frequency, setFrequency] = useState('Daily')
  const [busy, setBusy] = useState<string | null>(null)
  const [open, setOpen] = useState<string | null>(null)
  const [error, setError] = useState<string | null>(null)

  async function add(e: FormEvent) {
    e.preventDefault()
    setError(null)
    try {
      await post('/api/org/sites', { domain, frequency })
      setDomain('')
      toast.success('Added. The first check runs now in the background.')
      void sites.reload()
    } catch (err) {
      setError((err as Error).message)
    }
  }

  async function scan(s: Site) {
    setBusy(s.id)
    try {
      const r = await post<{ grade: string; score: number }>(`/api/org/sites/${s.id}/scan`)
      toast.success(`${s.domain}: grade ${r.grade} (${r.score}/100)`)
      void sites.reload()
    } catch (err) {
      toast.error((err as Error).message)
    } finally {
      setBusy(null)
    }
  }

  async function remove(s: Site) {
    if (!confirm(`Stop checking ${s.domain}? Its history is kept.`)) return
    try {
      await del(`/api/org/sites/${s.id}`)
      void sites.reload()
    } catch (err) {
      toast.error((err as Error).message)
    }
  }

  return (
    <>
      <PageHeader title="Websites and email" description="We check HTTPS, the certificate, security headers and email spoofing protection (SPF, DKIM, DMARC) on a schedule and alert you when something slips." />
      <Card className="mb-6">
        <CardHeader>
          <CardTitle>Add a website</CardTitle>
          <CardDescription>Enter the address your patients use. The first check runs straight away.</CardDescription>
        </CardHeader>
        <CardContent>
          <ErrorNote error={error} />
          <form onSubmit={add} className="flex flex-wrap gap-3">
            <Input className="min-w-60 flex-1" required placeholder="yourpractice.co.zw" value={domain} onChange={(e) => setDomain(e.target.value)} />
            <NativeSelect className="w-36" value={frequency} onChange={(e) => setFrequency(e.target.value)} aria-label="How often">
              <option value="Daily">Every day</option>
              <option value="Weekly">Every week</option>
            </NativeSelect>
            <Button type="submit"><Plus /> Add website</Button>
          </form>
        </CardContent>
      </Card>
      <Card>
        <CardHeader><CardTitle>Checked websites</CardTitle></CardHeader>
        <CardContent>
          {sites.loading && !sites.data ? <Loading /> : sites.data?.length === 0 ? <Empty>No websites yet.</Empty> : (
            <Table>
              <THead><TR><TH>Domain</TH><TH>Grade</TH><TH>Last check</TH><TH>Next</TH><TH /></TR></THead>
              <TBody>
                {sites.data?.map((s) => (
                  <Fragment key={s.id}>
                    <TR>
                      <TD><button className="inline-flex items-center gap-1.5 font-medium hover:text-primary" onClick={() => setOpen(open === s.id ? null : s.id)} aria-expanded={open === s.id}>
                          <ChevronRight className={`h-4 w-4 text-muted-foreground transition-transform ${open === s.id ? 'rotate-90' : ''}`} />{s.domain}
                        </button></TD>
                      <TD><GradeBadge grade={s.lastGrade} /> {s.lastScore != null && <span className="ml-1 text-xs text-muted-foreground">{s.lastScore}/100</span>}</TD>
                      <TD className="text-muted-foreground">{s.lastScanAt ? ago(s.lastScanAt) : 'Never'}</TD>
                      <TD className="text-muted-foreground">{s.frequency}</TD>
                      <TD className="whitespace-nowrap text-right">
                        <Button size="sm" variant="outline" disabled={busy === s.id} onClick={() => scan(s)}><Play /> {busy === s.id ? 'Checking…' : 'Check now'}</Button>
                        <Button size="icon" variant="ghost" onClick={() => remove(s)} aria-label={`Remove ${s.domain}`}><Trash2 /></Button>
                      </TD>
                    </TR>
                    {open === s.id && (
                      <TR><TD colSpan={5} className="bg-muted/40 p-0"><History site={s} /></TD></TR>
                    )}
                  </Fragment>
                ))}
              </TBody>
            </Table>
          )}
        </CardContent>
      </Card>
    </>
  )
}
