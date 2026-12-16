import { StrictMode } from 'react'
import { BRAND } from '@/lib/brand'
import { createRoot } from 'react-dom/client'
import { BrowserRouter } from 'react-router-dom'
import { Toaster } from 'sonner'
import './index.css'
import App from './App'

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <BrowserRouter basename="/app">
      <App />
      <Toaster position="top-right" richColors />
    </BrowserRouter>
  </StrictMode>,
)

document.title = `${BRAND} · Portal`
