import { BRAND } from '@/lib/brand'
import { useEffect, useState, type FormEvent } from 'react'
import { Link, Navigate, useNavigate } from 'react-router-dom'
import { Bot, MonitorPlay, ShieldCheck } from 'lucide-react'
import { get, post, refreshCsrf } from '@/lib/api'
import { Logo } from '@/components/Logo'
import { useAuth } from '@/lib/auth'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { Input } from '@/components/ui/input'
import { Field } from '@/components/ui/label'
import { ErrorNote } from '@/components/common'

function Shell({ children }: { children: React.ReactNode }) {
  return (
    <div className="grid min-h-full lg:grid-cols-2">
      <div className="hidden flex-col justify-between bg-sidebar p-10 text-sidebar-foreground lg:flex">
        <div className="flex items-center gap-3">
          <Logo className="h-10 w-10" />
          <span className="text-lg font-semibold text-white">{BRAND}</span>
        </div>
        <div className="max-w-md">
          <p className="mb-4 inline-flex items-center gap-2 rounded-full bg-white/10 px-3 py-1 text-xs font-medium text-highlight">
            <Bot className="h-3.5 w-3.5" /> Your AI IT department
          </p>
          <h2 className="text-3xl font-semibold leading-tight text-white">Your practice's IT and data protection, handled by AI and checked every day.</h2>
          <ul className="mt-6 grid gap-3 text-sm">
            {['AI answers staff IT questions in plain language, any time', 'Website and email security checked daily', 'Office network watched every 15 minutes', 'Safe one-click fixes, approved by your IT lead', 'Cyber and Data Protection Act readiness, tracked'].map((t) => (
              <li key={t} className="flex gap-2">
                <ShieldCheck className="h-5 w-5 shrink-0 text-highlight" /> {t}
              </li>
            ))}
          </ul>
        </div>
        <p className="text-xs text-sidebar-foreground/50">Nobody will ever ask you for your password, including IT.</p>
      </div>
      <div className="flex flex-col items-center justify-center gap-6 p-6">
        <div className="flex items-center gap-3 lg:hidden">
          <Logo />
          <span className="text-lg font-semibold">{BRAND}</span>
        </div>
        {children}
      </div>
    </div>
  )
}

export function LoginPage() {
  const { me, refresh } = useAuth()
  const navigate = useNavigate()
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [demo, setDemo] = useState(false)
  const [opening, setOpening] = useState(false)
  useEffect(() => {
    get<{ enabled: boolean }>('/api/auth/demo').then((d) => setDemo(d.enabled)).catch(() => setDemo(false))
  }, [])
  if (me) return <Navigate to="/" replace />

  async function openDemo() {
    setBusy(true)
    setOpening(true)
    setError(null)
    try {
      await refreshCsrf()
      await post('/api/auth/demo')
      await refreshCsrf()
      await refresh()
      navigate('/')
    } catch (err) {
      setError((err as Error).message)
    } finally {
      setBusy(false)
      setOpening(false)
    }
  }

  async function submit(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await refreshCsrf()
      await post('/api/auth/login', { email, password })
      await refresh()
      navigate('/')
    } catch (err) {
      setError((err as Error).message)
    } finally {
      setBusy(false)
    }
  }

  return (
    <Shell>
      <Card className="w-full max-w-sm">
        <CardHeader>
          <CardTitle className="text-xl">Sign in</CardTitle>
          <CardDescription>Staff accounts may only work from the practice's own network.</CardDescription>
        </CardHeader>
        <CardContent>
          <ErrorNote error={error} />
          <form onSubmit={submit} className="grid gap-4">
            <Field label="Email">
              <Input type="email" autoComplete="username" required value={email} onChange={(e) => setEmail(e.target.value)} />
            </Field>
            <Field label="Password">
              <Input type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} />
            </Field>
            <Button type="submit" disabled={busy}>{busy && !opening ? 'Signing in…' : 'Sign in'}</Button>
            {demo && (
              <>
                <div className="flex items-center gap-3 text-xs text-muted-foreground">
                  <span className="h-px flex-1 bg-border" /> or <span className="h-px flex-1 bg-border" />
                </div>
                <Button type="button" variant="outline" disabled={busy} onClick={openDemo}>
                  <MonitorPlay /> {opening ? 'Opening the demo…' : 'View the live demo'}
                </Button>
              </>
            )}
            <p className="text-center text-xs leading-relaxed text-muted-foreground">
              Forgot your password? Ask your practice's IT approver to reset it.
              <br />
              New practice? <Link className="font-medium text-primary underline-offset-4 hover:underline" to="/register">Start a free trial</Link>
            </p>
          </form>
        </CardContent>
      </Card>
    </Shell>
  )
}

export function RegisterPage() {
  const { me, refresh } = useAuth()
  const navigate = useNavigate()
  const [form, setForm] = useState({ organisationName: '', sector: 'Clinic', staffCount: '10', fullName: '', email: '', password: '' })
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  if (me) return <Navigate to="/" replace />
  const set = (k: keyof typeof form) => (e: React.ChangeEvent<HTMLInputElement>) => setForm({ ...form, [k]: e.target.value })

  async function submit(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await refreshCsrf()
      await post('/api/auth/register', { ...form, staffCount: Number(form.staffCount) || null })
      await refresh()
      navigate('/')
    } catch (err) {
      setError((err as Error).message)
    } finally {
      setBusy(false)
    }
  }

  return (
    <Shell>
      <Card className="w-full max-w-md">
        <CardHeader>
          <CardTitle className="text-xl">Start your free trial</CardTitle>
          <CardDescription>Set up your practice in a minute. You become its owner.</CardDescription>
        </CardHeader>
        <CardContent>
          <ErrorNote error={error} />
          <form onSubmit={submit} className="grid gap-4">
            <Field label="Practice name"><Input required value={form.organisationName} onChange={set('organisationName')} /></Field>
            <div className="grid grid-cols-2 gap-3">
              <Field label="Type"><Input value={form.sector} onChange={set('sector')} placeholder="Clinic, dental, pharmacy" /></Field>
              <Field label="Staff"><Input type="number" min={1} value={form.staffCount} onChange={set('staffCount')} /></Field>
            </div>
            <Field label="Your name"><Input required value={form.fullName} onChange={set('fullName')} /></Field>
            <Field label="Work email"><Input type="email" autoComplete="username" required value={form.email} onChange={set('email')} /></Field>
            <Field label="Password" hint="At least 10 characters with a number.">
              <Input type="password" autoComplete="new-password" required minLength={10} value={form.password} onChange={set('password')} />
            </Field>
            <Button type="submit" disabled={busy}>{busy ? 'Creating…' : 'Create practice account'}</Button>
            <p className="text-center text-xs text-muted-foreground">Already have an account? <Link className="font-medium text-primary underline-offset-4 hover:underline" to="/login">Sign in</Link></p>
          </form>
        </CardContent>
      </Card>
    </Shell>
  )
}
