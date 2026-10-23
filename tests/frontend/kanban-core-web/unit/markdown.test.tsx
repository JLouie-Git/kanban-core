import { useState } from 'react'
import { fireEvent, render, screen, within } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { MarkdownRenderer } from '@app/components/MarkdownRenderer'
import { MarkdownEditor } from '@app/components/MarkdownEditor'

describe('Markdown rendering', () => {
  it('renders headings, emphasis, lists, links and code', () => {
    const { container } = render(<MarkdownRenderer value={'# Heading\n\n**Bold** and *italic* with `inline`\n\n- First\n- Second\n\n1. Ordered\n\n[Docs](https://example.com)\n\n```ts\nconst ready = true\n```'} />)
    expect(screen.getByRole('heading', { name: 'Heading' })).toBeInTheDocument()
    expect(screen.getByText('Bold').tagName).toBe('STRONG')
    expect(screen.getByText('italic').tagName).toBe('EM')
    expect(screen.getAllByRole('list')).toHaveLength(2)
    expect(screen.getAllByRole('listitem')).toHaveLength(3)
    expect(screen.getByRole('link', { name: 'Docs' })).toHaveAttribute('href', 'https://example.com')
    expect(container.querySelector('pre code')).toHaveTextContent('const ready = true')
    expect(screen.getByText('inline').tagName).toBe('CODE')
  })

  it('preserves Unicode, plain text paragraphs and single line breaks', () => {
    const { container } = render(<MarkdownRenderer value={'Existing description 😀 ✅ ✓ 日本語\nSecond line\n\nAnother paragraph with <literal> text'} />)
    expect(container).toHaveTextContent('Existing description 😀 ✅ ✓ 日本語')
    expect(container.querySelectorAll('br')).toHaveLength(1)
    expect(container.querySelectorAll('p')).toHaveLength(2)
    expect(container).toHaveTextContent('Another paragraph with <literal> text')
  })

  it('renders HTML as text and does not embed images or interactive checklists', () => {
    const html = '<script>alert(1)</script>\n<img src=x onerror=alert(1)>\n<iframe src="https://evil.example"></iframe>'
    const { container } = render(<MarkdownRenderer value={`${html}\n\n![remote](https://evil.example/track)\n\n- [x] done`} />)
    expect(container.querySelector('script, img, iframe, input')).toBeNull()
    expect(container).toHaveTextContent('<script>alert(1)</script>')
    expect(container).toHaveTextContent('[x] done')
  })

  it.each([
    'javascript:alert%281%29', 'JaVaScRiPt:alert%281%29', 'javascript&#58;alert%281%29',
    'vbscript:msgbox%281%29', 'data:text/html;base64,PHNjcmlwdD4=', 'file:///etc/passwd',
  ])('blocks unsafe destination %s', destination => {
    render(<MarkdownRenderer value={`[Unsafe](${destination})`} />)
    expect(screen.getByText('Unsafe')).toBeInTheDocument()
    expect(screen.queryByRole('link')).not.toBeInTheDocument()
  })

  it.each(['https://example.com/path', 'http://example.com', 'mailto:person@example.com', '/projects/one', '../board', '#section'])('allows safe destination %s', destination => {
    render(<MarkdownRenderer value={`[Safe](${destination})`} />)
    expect(screen.getByRole('link', { name: 'Safe' })).toHaveAttribute('href', destination)
  })
})

describe('Markdown editor', () => {
  it('preserves source text and previews edits without submitting or changing the draft', () => {
    const submit = vi.fn(event => event.preventDefault())
    const initial = 'Existing plain text\n  indentation 😀 ✅\n\n<literal>'
    function Form() {
      const [value, setValue] = useState(initial)
      return <form onSubmit={submit}>
        <label htmlFor="description">Description</label>
        <MarkdownEditor id="description" value={value} maxLength={4000} onChange={event => setValue(event.target.value)} />
      </form>
    }
    render(<Form />)
    const input = screen.getByRole('textbox', { name: 'Description' })
    expect(input).toHaveValue(initial)
    expect(input).toHaveAttribute('maxlength', '4000')
    fireEvent.click(screen.getByRole('tab', { name: 'Preview' }))
    expect(input).toHaveValue(initial)
    expect(input).not.toBeVisible()
    expect(screen.getByRole('region', { name: 'Markdown preview' })).toHaveTextContent('indentation 😀 ✅')
    fireEvent.click(screen.getByRole('tab', { name: 'Write' }))
    fireEvent.change(input, { target: { value: '**Updated** ✅\nNext line' } })
    fireEvent.click(screen.getByRole('tab', { name: 'Preview' }))
    expect(within(screen.getByRole('region')).getByText('Updated').tagName).toBe('STRONG')
    fireEvent.click(screen.getByRole('tab', { name: 'Write' }))
    expect(input).toHaveValue('**Updated** ✅\nNext line')
    expect(submit).not.toHaveBeenCalled()
  })

  it('forwards validation, descriptions and disabled state', () => {
    render(<><p id="error">Required</p><MarkdownEditor aria-label="Comment" value="" disabled aria-invalid aria-describedby="error" /></>)
    const input = screen.getByRole('textbox', { name: 'Comment' })
    expect(input).toBeDisabled()
    expect(input).toHaveAttribute('aria-invalid', 'true')
    expect(input.getAttribute('aria-describedby')?.split(' ')).toContain('error')
    expect(screen.getByRole('tab', { name: 'Preview' })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Bold' })).toBeDisabled()
  })

  it.each([
    ['Heading', '### hello'], ['Bold', '**hello**'], ['Italic', '*hello*'],
    ['Quote', '> hello'], ['Code', '`hello`'], ['Link', '[hello](https://example.com)'],
    ['Bulleted list', '- hello'], ['Numbered list', '1. hello'],
  ])('applies %s to selected text through the controlled change handler', (label, expected) => {
    function Editor() {
      const [value, setValue] = useState('hello')
      return <MarkdownEditor aria-label="Content" value={value} onChange={event => setValue(event.target.value)} />
    }
    render(<Editor />)
    const input = screen.getByRole('textbox', { name: 'Content' }) as HTMLTextAreaElement
    input.focus()
    input.setSelectionRange(0, 5)
    fireEvent.click(screen.getByRole('button', { name: label, exact: true }))
    expect(input).toHaveValue(expected)
    expect(input).toHaveFocus()
  })

  it('formats selected lines without changing surrounding text', () => {
    function Editor() {
      const [value, setValue] = useState('Before\nOne\nTwo\nAfter')
      return <MarkdownEditor aria-label="Content" value={value} onChange={event => setValue(event.target.value)} />
    }
    render(<Editor />)
    const input = screen.getByRole('textbox') as HTMLTextAreaElement
    input.setSelectionRange(7, 14)
    fireEvent.click(screen.getByRole('button', { name: 'Numbered list' }))
    expect(input).toHaveValue('Before\n1. One\n2. Two\nAfter')
  })

  it('respects maximum length and read-only content', () => {
    const onChange = vi.fn()
    const { rerender } = render(<MarkdownEditor aria-label="Content" value="hello" maxLength={5} onChange={onChange} />)
    fireEvent.click(screen.getByRole('button', { name: 'Bold' }))
    expect(onChange).not.toHaveBeenCalled()
    rerender(<MarkdownEditor aria-label="Content" value="hello" readOnly onChange={onChange} />)
    expect(screen.getByRole('button', { name: 'Bold' })).toBeDisabled()
    fireEvent.click(screen.getByRole('tab', { name: 'Preview' }))
    expect(screen.getByRole('region')).toHaveTextContent('hello')
  })

  it('switches tabs using the keyboard', () => {
    render(<MarkdownEditor aria-label="Content" value="Draft" />)
    const write = screen.getByRole('tab', { name: 'Write' })
    const preview = screen.getByRole('tab', { name: 'Preview' })
    fireEvent.keyDown(write, { key: 'ArrowRight' })
    expect(preview).toHaveFocus()
    expect(preview).toHaveAttribute('aria-selected', 'true')
    fireEvent.keyDown(preview, { key: 'Home' })
    expect(write).toHaveFocus()
    expect(screen.getByRole('textbox')).toBeVisible()
  })
})
