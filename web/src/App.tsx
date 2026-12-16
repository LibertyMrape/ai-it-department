import { Navigate, Route, Routes } from 'react-router-dom'
import { AuthProvider, useAuth } from './lib/auth'
import { Layout } from './components/Layout'
import { Loading } from './components/common'
import { ErrorBoundary } from './components/ErrorBoundary'
import { LoginPage, RegisterPage } from './pages/Auth'
import { OverviewPage } from './pages/Overview'
import { HelpPage } from './pages/Help'
import { AssistantPage } from './pages/Assistant'
import { FixesPage } from './pages/Fixes'
import { SitesPage } from './pages/Sites'
import { OfficesPage } from './pages/Offices'
import { AlertsPage } from './pages/Alerts'
import { CompliancePage } from './pages/Compliance'
import { ReportsPage } from './pages/Reports'
import { TeamPage } from './pages/Team'
import { AuditPage } from './pages/Audit'
import { SettingsPage } from './pages/Settings'
import { BillingPage } from './pages/Billing'
import { ProviderPage } from './pages/Provider'

function Guarded() {
  const { me, loading } = useAuth()
  if (loading) return <Loading />
  if (!me) return <Navigate to="/login" replace />
  const approver = me.isApprover
  const owner = me.role === 'Owner'
  return (
    <Layout>
      <Routes>
        <Route path="/" element={<OverviewPage />} />
        <Route path="/assistant" element={<AssistantPage />} />
        <Route path="/help" element={<HelpPage />} />
        <Route path="/fixes" element={<FixesPage />} />
        <Route path="/settings" element={<SettingsPage />} />
        {approver && <Route path="/alerts" element={<AlertsPage />} />}
        {approver && <Route path="/sites" element={<SitesPage />} />}
        {approver && <Route path="/offices" element={<OfficesPage />} />}
        {approver && <Route path="/compliance" element={<CompliancePage />} />}
        {approver && <Route path="/reports" element={<ReportsPage />} />}
        {approver && <Route path="/team" element={<TeamPage />} />}
        {approver && <Route path="/audit" element={<AuditPage />} />}
        {owner && <Route path="/billing" element={<BillingPage />} />}
        {me.isPlatformAdmin && <Route path="/provider" element={<ProviderPage />} />}
        <Route path="*" element={<Navigate to="/" replace />} />
      </Routes>
    </Layout>
  )
}

export default function App() {
  return (
    <ErrorBoundary>
      <AuthProvider>
        <Routes>
          <Route path="/login" element={<LoginPage />} />
          <Route path="/register" element={<RegisterPage />} />
          <Route path="/*" element={<Guarded />} />
        </Routes>
      </AuthProvider>
    </ErrorBoundary>
  )
}
