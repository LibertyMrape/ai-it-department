import { Fragment, useEffect, useRef, useState, type FormEvent, type ReactNode } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { ArrowUp, Bot, FileText, Globe, Info, Network, ShieldCheck, Sparkles, User } from 'lucide-react'
import { post } from '@/lib/api'
import { useAuth } from '@/lib/auth'
import { cn } from '@/lib/utils'
import { BRAND } from '@/lib/brand'
import { Button } from '@/components/ui/button'
import { Card } from '@/components/ui/card'
import { Badge } from '@/components/ui/badge'
import { Textarea } from '@/components/ui/input'
import { PageHeader } from '@/components/common'

interface Turn {
  role: 'user' | 'assistant'
  text: string
  tools?: string[]
  reportId?: string | null
  reportTitle?: string | null
  error?: boolean
}

interface AssistantReply { reply: string; mode: string; toolsUsed: string[]; reportId?: string | null; reportTitle?: string | null }

const starters = [
  { icon: Network, text: 'Our internet is slow at the office. What should I check?' },
  { icon: Globe, text: 'Check the security of example.com' },
  { icon: ShieldCheck, text: 'How do we protect patient records under the Data Protection Act?' },
  { icon: Sparkles, text: 'What IT does a 12-person clinic need?' },
]

/** Light formatting for answers: paragraphs, bullet and numbered lists, simple tables and **bold**. */
function Rich({ text }: { text: string }) {
  const bold = (line: string): ReactNode[] =>
    line.split(/(\*\*[^*]+\*\*)/g).map((part, i) =>
      part.startsWith('**') && part.endsWith('**') ? <strong key={i} className="font-semibold">{part.slice(2, -2)}</strong> : <Fragment key={i}>{part}</Fragment>,
    )
  const cells = (line: string) => line.replace(/^\|/, '').replace(/\|$/, '').split('|').map((c) => c.trim())
  const blocks: ReactNode[] = []
  let list: { ordered: boolean; items: string[] } | null = null
  let table: string[][] = []
  const flushList = () => {
    if (!list) return
    const items = list.items.map((it, i) => <li key={i}>{bold(it)}</li>)
    blocks.push(list.ordered ? <ol key={blocks.length} className="ml-5 list-decimal space-y-1">{items}</ol> : <ul key={blocks.length} className="ml-5 list-disc space-y-1">{items}</ul>)
    list = null
  }
  const flushTable = () => {
    if (table.length === 0) return
    const [head, ...rows] = table
    blocks.push(
      <div key={blocks.length} className="overflow-x-auto rounded-lg border border-border">
        <table className="w-full text-left text-xs">
          <thead className="bg-muted/60 text-muted-foreground">
            <tr>{head.map((h, i) => <th key={i} className="px-3 py-2 font-medium">{bold(h)}</th>)}</tr>
          </thead>
          <tbody className="divide-y divide-border">
            {rows.map((r, i) => <tr key={i}>{r.map((c, j) => <td key={j} className="px-3 py-2 tabular-nums">{bold(c)}</td>)}</tr>)}
          </tbody>
        </table>
      </div>,
    )
    table = []
  }
  for (const raw of String(text ?? '').split('\n')) {
    const line = raw.trim()
    if (line.startsWith('|')) {
      flushList()
      if (!/^\|?[\s:|-]+\|?$/.test(line)) table.push(cells(line))
      continue
    }
    flushTable()
    const bullet = /^[-*•]\s+(.*)$/.exec(line)
    const num = /^\d+[.)]\s+(.*)$/.exec(line)
    if (bullet || num) {
      const ordered = !!num
      if (!list || list.ordered !== ordered) {
        flushList()
        list = { ordered, items: [] }
      }
      list.items.push((bullet ?? num)![1])
      continue
    }
    flushList()
    const plain = line.replace(/^#+\s*/, '')
    if (plain) blocks.push(<p key={blocks.length}>{bold(plain)}</p>)
  }
  flushList()
  flushTable()
  return <div className="grid gap-2.5">{blocks}</div>
}

const toolNames: Record<string, string> = {
  run_network_diagnostics: 'network test',
  office_agent_reports: 'office agent readings',
  check_domain_security: 'website security check',
  size_connectivity_and_cloud: 'bandwidth sizing',
  score_security_checklist: 'security checklist',
  list_plans: 'plan catalogue',
}

export function AssistantPage() {
  const { me } = useAuth()
  const [params] = useSearchParams()
  const [turns, setTurns] = useState<Turn[]>([])
  const [input, setInput] = useState('')
  const [busy, setBusy] = useState(false)
  const end = useRef<HTMLDivElement>(null)
  const started = useRef(false)
  const aiOn = !!me?.ai.enabled

  async function send(text: string) {
    const message = text.trim()
    if (!message || busy) return
    setInput('')
    setTurns((t) => [...t, { role: 'user', text: message }])
    setBusy(true)
    try {
      const r = await post<AssistantReply>('/api/org/assistant', { message })
      const reply = r && typeof r === 'object' && typeof r.reply === 'string' && r.reply.trim() ? r.reply : null
      setTurns((t) => [
        ...t,
        reply
          ? { role: 'assistant', text: reply, tools: Array.isArray(r.toolsUsed) ? r.toolsUsed.map(String) : [], reportId: r.reportId ?? null, reportTitle: r.reportTitle ?? null }
          : { role: 'assistant', text: 'I could not get an answer just now. Please try again in a moment.', error: true },
      ])
    } catch (e) {
      setTurns((t) => [...t, { role: 'assistant', text: (e as Error).message, error: true }])
    } finally {
      setBusy(false)
    }
  }

  useEffect(() => {
    const q = params.get('q')
    if (q && !started.current) {
      started.current = true
      void send(q)
    }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  // Braces matter: newer browsers return a promise from scrollIntoView, and React would call it as a cleanup.
  useEffect(() => {
    end.current?.scrollIntoView({ behavior: 'smooth', block: 'end' })
  }, [turns, busy])

  function submit(e: FormEvent) {
    e.preventDefault()
    void send(input)
  }

  return (
    <>
      <PageHeader
        title="AI assistant"
        description={`Ask ${BRAND} anything about your practice's IT. It can check a website's security, size your network and explain fixes in plain language.`}
        actions={
          aiOn ? (
            <Badge variant="accent" className="h-7 px-3"><Sparkles className="h-3.5 w-3.5" /> AI on{me?.ai.model ? ` · ${me.ai.model}` : ''}</Badge>
          ) : (
            <Badge variant="outline" className="h-7 px-3">Basic mode</Badge>
          )
        }
      />

      <Card className="flex h-[calc(100dvh-14rem)] min-h-[26rem] flex-col overflow-hidden">
        {!aiOn && (
          <div className="flex items-start gap-2 border-b border-border bg-muted/40 px-4 py-2.5 text-xs text-muted-foreground sm:px-6">
            <Info className="mt-0.5 h-3.5 w-3.5 shrink-0" />
            <span>Basic mode: answers come from {BRAND}'s built-in rules until the site owner adds an AI provider key in the server settings.</span>
          </div>
        )}
        <div className="flex-1 overflow-y-auto px-4 py-6 sm:px-6">
          {turns.length === 0 ? (
            <div className="mx-auto flex h-full max-w-2xl flex-col items-center justify-center text-center">
              <div className="grid h-12 w-12 place-items-center rounded-xl bg-primary text-primary-foreground">
                <Bot className="h-6 w-6" />
              </div>
              <h2 className="mt-4 text-lg font-semibold">How can I help with IT today?</h2>
              <p className="mt-1 text-sm text-muted-foreground">Never type a password here. Nobody needs it, including IT.</p>
              <div className="mt-6 grid w-full gap-2 sm:grid-cols-2">
                {starters.map((s) => (
                  <button
                    key={s.text}
                    onClick={() => void send(s.text)}
                    className="flex items-start gap-3 rounded-lg border border-border bg-card p-3 text-left text-sm transition-colors hover:border-primary/40 hover:bg-muted/50"
                  >
                    <s.icon className="mt-0.5 h-4 w-4 shrink-0 text-accent" />
                    <span>{s.text}</span>
                  </button>
                ))}
              </div>
            </div>
          ) : (
            <div className="mx-auto grid max-w-3xl gap-5">
              {turns.map((t, i) => (
                <div key={i} className={cn('flex gap-3', t.role === 'user' && 'flex-row-reverse')}>
                  <div className={cn('grid h-8 w-8 shrink-0 place-items-center rounded-full', t.role === 'user' ? 'bg-secondary text-secondary-foreground' : 'bg-primary text-primary-foreground')}>
                    {t.role === 'user' ? <User className="h-4 w-4" /> : <Bot className="h-4 w-4" />}
                  </div>
                  <div
                    className={cn(
                      'max-w-[85%] rounded-xl px-4 py-3 text-sm leading-relaxed',
                      t.role === 'user' ? 'bg-primary text-primary-foreground' : 'border border-border bg-background',
                      t.error && 'border-destructive/30 bg-destructive/5 text-destructive',
                    )}
                  >
                    {t.role === 'assistant' && !t.error ? <Rich text={t.text} /> : <p className="whitespace-pre-line">{t.text}</p>}
                    {t.reportId && (
                      <a
                        className="mt-3 inline-flex items-center gap-1.5 text-xs font-medium text-primary underline-offset-4 hover:underline"
                        href={`/api/reports/${t.reportId}?format=html`}
                        target="_blank"
                        rel="noreferrer"
                      >
                        <FileText className="h-3.5 w-3.5" /> Open report{t.reportTitle ? `: ${t.reportTitle}` : ''}
                      </a>
                    )}
                    {t.tools && t.tools.length > 0 && (
                      <p className="mt-3 border-t border-border pt-2 text-[11px] text-muted-foreground">Checked with: {t.tools.map((x) => toolNames[x] ?? x.replace(/_/g, ' ')).join(', ')}</p>
                    )}
                  </div>
                </div>
              ))}
              {busy && (
                <div className="flex gap-3">
                  <div className="grid h-8 w-8 shrink-0 place-items-center rounded-full bg-primary text-primary-foreground"><Bot className="h-4 w-4" /></div>
                  <div className="flex items-center gap-1 rounded-xl border border-border bg-background px-4 py-3">
                    {[0, 1, 2].map((d) => <span key={d} className="h-1.5 w-1.5 animate-bounce rounded-full bg-muted-foreground" style={{ animationDelay: `${d * 150}ms` }} />)}
                  </div>
                </div>
              )}
              <div ref={end} />
            </div>
          )}
        </div>
        <form onSubmit={submit} className="border-t border-border bg-card p-3 sm:p-4">
          <div className="mx-auto flex max-w-3xl items-end gap-2">
            <Textarea
              rows={1}
              maxLength={2000}
              value={input}
              onChange={(e) => setInput(e.target.value)}
              onKeyDown={(e) => {
                if (e.key === 'Enter' && !e.shiftKey) {
                  e.preventDefault()
                  void send(input)
                }
              }}
              placeholder="Ask about your network, website, email security or a problem at the office…"
              className="max-h-40 min-h-[44px] resize-none"
              aria-label="Message"
            />
            <Button type="submit" size="icon" className="h-11 w-11 shrink-0" disabled={busy || !input.trim()} aria-label="Send">
              <ArrowUp />
            </Button>
          </div>
          <p className="mx-auto mt-2 max-w-3xl text-[11px] text-muted-foreground">
            For a problem at the office, <Link className="underline" to="/help">ask IT</Link> so your approver sees it and can run a fix.
          </p>
        </form>
      </Card>
    </>
  )
}
