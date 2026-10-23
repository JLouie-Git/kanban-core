import { useId, useImperativeHandle, useRef, useState, type ComponentProps } from 'react'
import { MarkdownRenderer } from './MarkdownRenderer'

type MarkdownEditorProps = Omit<ComponentProps<'textarea'>, 'value' | 'defaultValue' | 'children'> & {
  value: string
}

const formattingActions = [
  { label: 'Heading', prefix: '### ', suffix: '', placeholder: 'Heading', block: true, icon: 'M5 4v16M19 4v16M5 12h14' },
  { label: 'Bold', prefix: '**', suffix: '**', placeholder: 'bold text', icon: 'M7 12h7a4 4 0 0 0 0-8H7v16h8a4 4 0 0 0 0-8H7' },
  { label: 'Italic', prefix: '*', suffix: '*', placeholder: 'italic text', icon: 'M10 4h8M6 20h8M14 4 10 20' },
  { label: 'Quote', prefix: '> ', suffix: '', placeholder: 'quote', block: true, icon: 'M9 5h12M9 12h12M9 19h12M3 5v14' },
  { label: 'Code', prefix: '`', suffix: '`', placeholder: 'code', icon: 'm8 6-6 6 6 6M16 6l6 6-6 6' },
  { label: 'Link', prefix: '[', suffix: '](https://example.com)', placeholder: 'link text', icon: 'm10 13 4-4M8 16l-1 1a4 4 0 0 1-6-6l4-4a4 4 0 0 1 6 0M13 8l1-1a4 4 0 0 1 6 6l-4 4a4 4 0 0 1-6 0' },
  { label: 'Bulleted list', prefix: '- ', suffix: '', placeholder: 'list item', block: true, icon: 'M9 5h12M9 12h12M9 19h12M3 5h.01M3 12h.01M3 19h.01' },
  { label: 'Numbered list', prefix: '1. ', suffix: '', placeholder: 'list item', block: true, icon: 'M10 5h11M10 12h11M10 19h11M3 3h1v6M2 13h3l-3 6h3' },
]

export function MarkdownEditor({ value, disabled, readOnly, ref, 'aria-describedby': describedBy, ...props }: MarkdownEditorProps) {
  const [showPreview, setShowPreview] = useState(false)
  const textareaRef = useRef<HTMLTextAreaElement>(null)
  useImperativeHandle(ref, () => textareaRef.current!, [])
  const editorId = useId()
  const writeId = `${editorId}-write`
  const previewId = `${editorId}-preview`
  const panelId = `${editorId}-panel`

  function format(action: typeof formattingActions[number]) {
    const textarea = textareaRef.current
    if (!textarea || disabled || readOnly) return
    let start = textarea.selectionStart
    const end = textarea.selectionEnd
    // Block formatting starts at the beginning of the selected line.
    if (action.block) start = start > 0 ? value.lastIndexOf('\n', start - 1) + 1 : 0
    const selected = value.slice(start, end) || action.placeholder
    let replacement = `${action.prefix}${selected}${action.suffix}`
    if (action.block) {
      replacement = selected.split('\n').map((line, index) => {
        const prefix = action.label === 'Numbered list' ? `${index + 1}. ` : action.prefix
        return `${prefix}${line}`
      }).join('\n')
    }
    const nextValue = value.slice(0, start) + replacement + value.slice(end)
    if (props.maxLength !== undefined && nextValue.length > props.maxLength) return
    // Use a native input event so existing controlled onChange and draft guards still run.
    const setter = Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!
    setter.call(textarea, nextValue)
    textarea.dispatchEvent(new Event('input', { bubbles: true }))
    textarea.focus()
    textarea.setSelectionRange(start + action.prefix.length, start + replacement.length - action.suffix.length)
  }

  return (
    <div className="markdown-editor">
      <div className="markdown-editor-header">
        <div className="markdown-editor-tabs" role="tablist" aria-label="Markdown editor mode">
          {['Write', 'Preview'].map((label, index) => {
            const selected = showPreview === (index === 1)
            return <button key={label} type="button" role="tab" id={index === 0 ? writeId : previewId}
              aria-selected={selected} aria-controls={panelId} tabIndex={selected ? 0 : -1} disabled={disabled}
              onClick={() => setShowPreview(index === 1)} onKeyDown={event => {
                if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return
                event.preventDefault()
                const nextPreview = event.key === 'End' || (event.key !== 'Home' && !showPreview)
                setShowPreview(nextPreview)
                document.getElementById(nextPreview ? previewId : writeId)?.focus()
              }}>{label}</button>
          })}
        </div>
        {!showPreview ? <div className="markdown-editor-toolbar" role="group" aria-label="Markdown formatting">
          {formattingActions.map(action => <button key={action.label} type="button" aria-label={action.label} title={action.label}
            disabled={disabled || readOnly} onMouseDown={event => event.preventDefault()} onClick={() => format(action)}>
            <svg viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="1.7" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
              <path d={action.icon} />
            </svg>
          </button>)}
        </div> : null}
      </div>
      <div id={panelId} role="tabpanel" aria-labelledby={showPreview ? previewId : writeId} className="markdown-editor-panel">
        <textarea {...props} ref={textareaRef} value={value} disabled={disabled} readOnly={readOnly}
          hidden={showPreview} aria-describedby={describedBy} />
        {showPreview ? <div className="markdown-editor-preview" role="region" aria-label="Markdown preview">
          {value ? <MarkdownRenderer value={value} /> : <p>Nothing to preview.</p>}
        </div> : null}
      </div>
    </div>
  )
}
