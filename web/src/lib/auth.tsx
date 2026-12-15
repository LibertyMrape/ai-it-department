import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from 'react'
import { get, post, refreshCsrf } from './api'
import type { Me } from './types'

interface AuthState {
  me: Me | null
  loading: boolean
  refresh: () => Promise<void>
  signOut: () => Promise<void>
}

const AuthContext = createContext<AuthState>({ me: null, loading: true, refresh: async () => {}, signOut: async () => {} })

export function AuthProvider({ children }: { children: ReactNode }) {
  const [me, setMe] = useState<Me | null>(null)
  const [loading, setLoading] = useState(true)
  const refresh = useCallback(async () => {
    try {
      await refreshCsrf()
      setMe(await get<Me>('/api/org/me'))
    } catch {
      setMe(null)
    } finally {
      setLoading(false)
    }
  }, [])
  const signOut = useCallback(async () => {
    await post('/api/auth/logout')
    setMe(null)
    await refreshCsrf()
  }, [])
  useEffect(() => {
    void refresh()
  }, [refresh])
  return <AuthContext.Provider value={{ me, loading, refresh, signOut }}>{children}</AuthContext.Provider>
}

export const useAuth = () => useContext(AuthContext)
