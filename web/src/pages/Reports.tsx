import { useState } from 'react'
import { Download, ExternalLink, FileBarChart } from 'lucide-react'
import { useApi } from '@/lib/hooks'
import { ago } from '@/lib/utils'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { NativeSelect } from '@/components/ui/input'
import { Badge } from '@/components/ui/badge'
import { Table, TBody, TD, TH, THead, TR } from '@/components/ui/table'
import { Empty, GradeBadge, Loading, PageHeader, VerdictBadge } from '@/components/common'

interface Check { id: string; kind: string; subject: string; score?: number; grade?: string; verdict?: string; summary: string; source: string; createdAt: string; hasReport: boolean }

const kindName: Record<string, string> = { WebsiteSecurity: 'Website', OfficeNetwork: 'Office', SecurityChecklist: 'Security checklist', DataProtection: 'Data protection' }

export function ReportsPage() {
  const now = new Date()
  const [year, setYear] = useState(now.getFullYear())
  const [quarter, setQuarter] = useState(Math.floor(now.getMonth() / 3) + 1)
  const checks = useApi<Check[]>('/api/org/checks?limit=100')
  const [showAll, setShowAll] = useState(false)
  const rows = showAll ? checks.data ?? [] : (checks.data ?? []).slice(0, 10)
  const q = `/api/org/reports/quarterly?year=${year}&quarter=${quarter}`

  return (
    <>
      <PageHeader title="Reports" description="The quarterly report sums up websites, office health, alerts, fixes, help requests and compliance. Share it with the practice owner or an auditor." />
      <Card className="mb-6">
        <CardHeader>
          <CardTitle className="flex items-center gap-2"><FileBarChart className="h-4 w-4" /> Quarterly IT and data protection report</CardTitle>
          <CardDescription>Made from your saved checks. Nothing is sent anywhere.</CardDescription>
        </CardHeader>
        <CardContent className="flex flex-wrap items-center gap-3">
          <NativeSelect className="w-28" value={year} onChange={(e) => setYear(Number(e.target.value))} aria-label="Year">
            {[now.getFullYear() - 1, now.getFullYear()].map((y) => <option key={y} value={y}>{y}</option>)}
          </NativeSelect>
          <NativeSelect className="w-28" value={quarter} onChange={(e) => setQuarter(Number(e.target.value))} aria-label="Quarter">
            {[1, 2, 3, 4].map((n) => <option key={n} value={n}>Q{n}</option>)}
          </NativeSelect>
          <Button asChild><a href={`${q}&format=html`} target="_blank" rel="noopener noreferrer"><ExternalLink /> Open report</a></Button>
          <Button asChild variant="outline"><a href={`${q}&format=md`}><Download /> Download Markdown</a></Button>
        </CardContent>
      </Card>
      <Card>
        <CardHeader><CardTitle>Recent checks</CardTitle></CardHeader>
        <CardContent>
          {checks.loading && !checks.data ? <Loading /> : checks.data?.length === 0 ? <Empty>No checks yet.</Empty> : (
            <Table>
              <THead><TR><TH>When</TH><TH>Type</TH><TH>Subject</TH><TH>Result</TH><TH>Summary</TH><TH /></TR></THead>
              <TBody>
                {rows.map((c) => (
                  <TR key={c.id}>
                    <TD className="whitespace-nowrap text-muted-foreground">{ago(c.createdAt)}</TD>
                    <TD><Badge variant="outline">{kindName[c.kind] ?? c.kind}</Badge></TD>
                    <TD>{c.subject}</TD>
                    <TD>{c.grade ? <GradeBadge grade={c.grade} /> : c.verdict ? <VerdictBadge verdict={c.verdict} /> : c.score != null ? `${c.score}%` : ''}</TD>
                    <TD className="max-w-sm truncate text-muted-foreground">{c.summary}</TD>
                    <TD>{c.hasReport && <a className="text-primary" href={`/api/org/checks/${c.id}/report`} target="_blank" rel="noopener noreferrer" aria-label="Open report"><ExternalLink className="h-4 w-4" /></a>}</TD>
                  </TR>
                ))}
              </TBody>
            </Table>
          )}
          {(checks.data?.length ?? 0) > 10 && (
            <div className="mt-4 flex justify-center">
              <Button variant="outline" size="sm" onClick={() => setShowAll(!showAll)}>{showAll ? 'Show fewer' : `Show all ${checks.data?.length} checks`}</Button>
            </div>
          )}
        </CardContent>
      </Card>
    </>
  )
}
