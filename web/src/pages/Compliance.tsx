import { useEffect, useState } from 'react'
import { toast } from 'sonner'
import { Save } from 'lucide-react'
import { put } from '@/lib/api'
import { useApi } from '@/lib/hooks'
import { useAuth } from '@/lib/auth'
import { ago } from '@/lib/utils'
import type { ChecklistItem } from '@/lib/types'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Checkbox } from '@/components/ui/switch'
import { Tabs, TabsContent, TabsList, TabsTrigger } from '@/components/ui/tabs'
import { ErrorNote, Loading, PageHeader } from '@/components/common'

interface State { items: ChecklistItem[]; answers: Record<string, boolean>; percent: number; grade: string; updatedAt?: string; updatedBy?: string }

function Checklist({ framework, intro }: { framework: string; intro: string }) {
  const { me } = useAuth()
  const { data, error, loading, reload } = useApi<State>(`/api/org/compliance/${framework}`)
  const [answers, setAnswers] = useState<Record<string, boolean>>({})
  const [busy, setBusy] = useState(false)
  useEffect(() => {
    if (data) setAnswers(data.answers ?? {})
  }, [data])
  if (loading && !data) return <Loading />
  if (!data) return <ErrorNote error={error} />
  const total = data.items.reduce((s, i) => s + i.weight, 0)
  const done = data.items.filter((i) => answers[i.id]).reduce((s, i) => s + i.weight, 0)
  const pct = total ? Math.round((done / total) * 100) : 0
  const canEdit = me?.isApprover

  async function save() {
    setBusy(true)
    try {
      const r = await put<{ percent: number; grade: string }>(`/api/org/compliance/${framework}`, { answers })
      toast.success(`Saved. Score ${Math.round(r.percent)}% (grade ${r.grade}).`)
      void reload()
    } catch (e) {
      toast.error((e as Error).message)
    } finally {
      setBusy(false)
    }
  }

  return (
    <Card>
      <CardHeader className="flex-row flex-wrap items-start justify-between gap-4">
        <div>
          <CardTitle>{pct}% in place</CardTitle>
          <CardDescription>{intro}{data.updatedAt ? ` Last updated ${ago(data.updatedAt)} by ${data.updatedBy}.` : ''}</CardDescription>
        </div>
        {canEdit && <Button onClick={save} disabled={busy}><Save /> {busy ? 'Saving…' : 'Save'}</Button>}
      </CardHeader>
      <CardContent>
        <div className="mb-4 h-2 rounded-full bg-muted"><div className="h-2 rounded-full bg-primary transition-all" style={{ width: `${pct}%` }} /></div>
        <ul className="divide-y divide-border">
          {data.items.map((i) => (
            <li key={i.id} className="flex gap-3 py-3">
              <Checkbox
                id={`${framework}-${i.id}`}
                className="mt-0.5"
                disabled={!canEdit}
                checked={!!answers[i.id]}
                onCheckedChange={(v) => setAnswers({ ...answers, [i.id]: v === true })}
              />
              <label htmlFor={`${framework}-${i.id}`} className="grid gap-1 text-sm">
                <span className="font-medium">{i.question}</span>
                <span className="text-muted-foreground">{i.why}</span>
                {!answers[i.id] && <span className="text-xs text-primary">How to fix: {i.fix}</span>}
              </label>
            </li>
          ))}
        </ul>
      </CardContent>
    </Card>
  )
}

export function CompliancePage() {
  return (
    <>
      <PageHeader title="Compliance" description="Simple yes or no checklists. Your answers feed the quarterly report you can show to a client, an auditor or the regulator." />
      <Tabs defaultValue="data-protection">
        <TabsList>
          <TabsTrigger value="data-protection">Data protection (CDPA)</TabsTrigger>
          <TabsTrigger value="security">Security basics</TabsTrigger>
        </TabsList>
        <TabsContent value="data-protection">
          <Checklist framework="data-protection" intro="Based on Zimbabwe's Cyber and Data Protection Act. A guide, not legal advice." />
        </TabsContent>
        <TabsContent value="security">
          <Checklist framework="security" intro="The basics every small practice should have." />
        </TabsContent>
      </Tabs>
    </>
  )
}
