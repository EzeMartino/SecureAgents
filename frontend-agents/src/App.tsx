import { useState } from 'react'
import type { KeyboardEvent } from 'react'
import './App.css'

interface ChatResponseDto {
  author: string
  message: string
}

const apiUrl = import.meta.env.VITE_API_URL?.replace(/\/$/, '')

const ORCHESTRATOR_URLS = apiUrl
  ? [`${apiUrl}/api/orchestrate`]
  : ['http://localhost:52031/api/orchestrate', 'https://localhost:52030/api/orchestrate']

function App() {
  const [requirement, setRequirement] = useState<string>('')
  const [submittedRequirement, setSubmittedRequirement] = useState<string>('')
  const [chatHistory, setChatHistory] = useState<ChatResponseDto[]>([])
  const [isLoading, setIsLoading] = useState<boolean>(false)

  const handleSendRequest = async () => {
    const trimmedRequirement = requirement.trim()

    if (!trimmedRequirement || isLoading) return

    setIsLoading(true)
    setSubmittedRequirement(trimmedRequirement)
    setChatHistory([])

    try {
      let response: Response | undefined
      let lastError: unknown

      for (const url of ORCHESTRATOR_URLS) {
        try {
          response = await fetch(url, {
            method: 'POST',
            headers: {
              'Content-Type': 'application/json',
            },
            body: JSON.stringify({ requirement: trimmedRequirement }),
          })

          if (response.ok) break
        } catch (error) {
          lastError = error
        }
      }

      if (!response?.ok) {
        throw lastError ?? new Error(`Agent API responded with ${response?.status}`)
      }

      const data: ChatResponseDto[] = await response.json()
      setChatHistory(data)
    } catch (error) {
      console.error('Error connecting to Agent API:', error)
      setChatHistory([
        {
          author: 'System Error',
          message:
            `Failed to connect to the Orchestrator. Check that the C# API is running on ${ORCHESTRATOR_URLS.join(' or ')}.`,
        },
      ])
    } finally {
      setIsLoading(false)
    }
  }

  const handleComposerKeyDown = (event: KeyboardEvent<HTMLTextAreaElement>) => {
    if (event.key === 'Enter' && !event.shiftKey) {
      event.preventDefault()
      void handleSendRequest()
    }
  }

  return (
    <div className="app-container">
      <header className="app-header">
        <div className="avatar" aria-hidden="true">
          SA
        </div>
        <div>
          <p className="eyebrow">SecureAgents</p>
          <h1>AI Agent Orchestrator</h1>
          <p className="status">{isLoading ? 'Agents are typing...' : 'Online'}</p>
        </div>
      </header>

      <main>
        <section className="chat-section" aria-label="Agent responses">
          {!submittedRequirement && chatHistory.length === 0 && !isLoading ? (
            <div className="empty-state">
              <span className="empty-icon" aria-hidden="true">
                AI
              </span>
              <p>Send a requirement to start the agent conversation.</p>
            </div>
          ) : null}

          {submittedRequirement ? (
            <article className="message user-message">
              <pre className="message-content">{submittedRequirement}</pre>
            </article>
          ) : null}

          {isLoading ? (
            <article className="message agent-message typing-message" aria-live="polite">
              <div className="message-author">Agents</div>
              <div className="typing-dots" aria-label="Waiting for agents">
                <span></span>
                <span></span>
                <span></span>
              </div>
            </article>
          ) : null}

          {chatHistory.map((msg, index) => (
            <article
              key={`${msg.author}-${index}`}
              className={`message agent-message ${msg.author.toLowerCase().replace(/\s+/g, '-')}`}
            >
              <div className="message-author">{msg.author}</div>
              <pre className="message-content">{msg.message}</pre>
            </article>
          ))}
        </section>

        <section className="input-section" aria-label="Send requirement">
          <textarea
            placeholder="Write a requirement for the agents..."
            value={requirement}
            onChange={(event) => setRequirement(event.target.value)}
            onKeyDown={handleComposerKeyDown}
            disabled={isLoading}
            rows={1}
          />
          <button
            type="button"
            aria-label="Send to Agents"
            onClick={handleSendRequest}
            disabled={isLoading || !requirement.trim()}
          >
            {isLoading ? '...' : 'Send'}
          </button>
        </section>
      </main>
    </div>
  )
}

export default App
