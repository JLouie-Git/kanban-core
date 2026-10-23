import ReactMarkdown from 'react-markdown'
import remarkBreaks from 'remark-breaks'
import './markdown.css'

const allowedElements = [
  'p', 'br', 'h1', 'h2', 'h3', 'h4', 'h5', 'h6', 'strong', 'em',
  'ul', 'ol', 'li', 'a', 'code', 'pre', 'blockquote', 'hr',
]
const remarkPlugins = [remarkBreaks]

function safeLink(url: string) {
  // Resolve relative links too, so browser-normalized control characters cannot hide a scheme.
  try {
    const parsed = new URL(url, 'https://markdown.invalid')
    if (['https:', 'http:', 'mailto:'].includes(parsed.protocol)) return url
  } catch {
    // Malformed destinations are rendered as text rather than clickable links.
  }
  return undefined
}

export function MarkdownRenderer({ value, className = '' }: { value: string; className?: string }) {
  return (
    <div className={`markdown-content ${className}`}>
      <ReactMarkdown
        allowedElements={allowedElements}
        remarkPlugins={remarkPlugins}
        urlTransform={safeLink}
        components={{ a: ({ href, children }) => href ? <a href={href} target="_blank" rel="noopener noreferrer">{children}</a> : <>{children}</> }}
      >
        {value}
      </ReactMarkdown>
    </div>
  )
}
