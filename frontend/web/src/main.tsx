import React from 'react'
import ReactDOM from 'react-dom/client'
import 'bootstrap/dist/css/bootstrap.min.css'
import './styles.css'
import './styles.auth.css'
import './styles.platform.css'
import './styles.business.css'
import './styles.release.css'
import './styles.pos.css'
import App from './App'
import { LocalizationProvider } from './Localization'
import PlatformNoticeBanner from './PlatformNoticeBanner'
import { ActionFeedbackProvider } from './ActionFeedback'

// Discard obsolete invitation secrets from old links before rendering sign-in.
const invitationToken = new URLSearchParams(window.location.search).get('invite')
if (invitationToken) window.history.replaceState(null, '', window.location.pathname)

ReactDOM.createRoot(document.getElementById('root')!).render(
  <React.StrictMode>
    <LocalizationProvider>
    <ActionFeedbackProvider>
      <PlatformNoticeBanner />
      <App />
    </ActionFeedbackProvider>
    </LocalizationProvider>
  </React.StrictMode>
)
