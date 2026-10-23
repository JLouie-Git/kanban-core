import { useId, useState, type ComponentProps } from 'react'
import { MarkdownRenderer } from './MarkdownRenderer'

type MarkdownEditorProps = Omit<ComponentProps<'textarea'>, 'value' | 'defaultValue' | 'children'> & {
  value: string
}

export function MarkdownEditor({ value, disabled, readOnly, 'aria-describedby': describedBy, ...props }: MarkdownEditorProps) {
  const [showPreview, setShowPreview] = useState(false)
  const helpId = useId()
  const previewId = useId()
  return (
    <div className="markdown-editor">
      <textarea {...props} value={value} disabled={disabled} readOnly={readOnly}
        aria-describedby={[describedBy, helpId].filter(Boolean).join(' ')} />
      <div className="markdown-editor-tools">
        <small id={helpId}>Markdown: # heading, **bold**, *italic*, - list, [link](https://…), `code`.</small>
        <button type="button" className="secondary-button" disabled={disabled}
          aria-expanded={showPreview} aria-controls={previewId} onClick={() => setShowPreview(current => !current)}>
          {showPreview ? 'Hide preview' : 'Show preview'}
        </button>
      </div>
      {showPreview ? <div id={previewId} className="markdown-editor-preview" role="region" aria-label="Markdown preview">
        {value ? <MarkdownRenderer value={value} /> : <p>Nothing to preview.</p>}
      </div> : null}
    </div>
  )
}
