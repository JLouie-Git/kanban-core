import { useState } from 'react'
import { act, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { MarkdownEditor } from '@app/components/MarkdownEditor'

function Editor({ initial = '', disabled = false, readOnly = false }: { initial?: string; disabled?: boolean; readOnly?: boolean }) {
  const [value, setValue] = useState(initial)
  return <>
    <MarkdownEditor aria-label="Content" value={value} disabled={disabled} readOnly={readOnly} onChange={event => setValue(event.target.value)} />
    <button onClick={() => setValue('Server replacement')}>Reload draft</button>
  </>
}

function input() { return screen.getByRole('textbox', { name: 'Content' }) as HTMLTextAreaElement }

function edit(next: string, inputType = 'insertText', start = next.length, end = start, isComposing = false) {
  const textarea = input()
  fireEvent(textarea, new InputEvent('beforeinput', { bubbles: true, cancelable: true, inputType, isComposing }))
  fireEvent.input(textarea, { target: { value: next, selectionStart: start, selectionEnd: end }, inputType, isComposing })
}

function undo() { fireEvent.keyDown(input(), { key: 'z', ctrlKey: true }) }
function redo() { fireEvent.keyDown(input(), { key: 'y', ctrlKey: true }) }

afterEach(() => vi.restoreAllMocks())

describe('Markdown editor history', () => {
  it('groups uninterrupted typing and separates it from toolbar formatting without a browser editing API', () => {
    render(<Editor />)
    expect(document.execCommand).toBeUndefined()
    expect(screen.getByRole('button', { name: 'Undo', exact: true })).toBeDisabled()
    edit('h')
    edit('he')
    edit('hello')
    input().setSelectionRange(0, 5)
    fireEvent.click(screen.getByRole('button', { name: 'Bold' }))
    expect(input()).toHaveValue('**hello**')
    undo()
    expect(input()).toHaveValue('hello')
    expect(input().selectionStart).toBe(0)
    expect(input().selectionEnd).toBe(5)
    undo()
    expect(input()).toHaveValue('')
    redo()
    expect(input()).toHaveValue('hello')
    redo()
    expect(input()).toHaveValue('**hello**')
    expect(input().value.slice(input().selectionStart, input().selectionEnd)).toBe('hello')
  })

  it('starts a new typing group after a pause', () => {
    let time = 1000
    vi.spyOn(Date, 'now').mockImplementation(() => time)
    render(<Editor />)
    edit('h')
    time += 200
    edit('he')
    time += 1500
    edit('hey')
    undo()
    expect(input()).toHaveValue('he')
    undo()
    expect(input()).toHaveValue('')
  })

  it('separates typing after a cursor move and restores the caret', () => {
    render(<Editor />)
    edit('ab')
    input().setSelectionRange(0, 0)
    fireEvent.select(input())
    edit('Xab', 'insertText', 1)
    undo()
    expect(input()).toHaveValue('ab')
    expect(input().selectionStart).toBe(0)
    redo()
    expect(input()).toHaveValue('Xab')
    expect(input().selectionStart).toBe(1)
  })

  it.each([
    ['deleteContentBackward', 5, 'hell', 4, 'hel', 3],
    ['deleteContentForward', 0, 'ello', 0, 'llo', 0],
  ] as const)('groups consecutive %s edits', (inputType, beforeCaret, first, firstCaret, second, secondCaret) => {
    render(<Editor initial="hello" />)
    input().setSelectionRange(beforeCaret, beforeCaret)
    edit(first, inputType, firstCaret)
    edit(second, inputType, secondCaret)
    undo()
    expect(input()).toHaveValue('hello')
    expect(input().selectionStart).toBe(beforeCaret)
    redo()
    expect(input()).toHaveValue(second)
    expect(input().selectionStart).toBe(secondCaret)
  })

  it('treats paste and cut as separate steps and restores replaced selections', () => {
    render(<Editor initial="hello world" />)
    input().setSelectionRange(6, 11, 'backward')
    edit('hello 日本語 😀', 'insertFromPaste')
    undo()
    expect(input()).toHaveValue('hello world')
    expect(input().selectionStart).toBe(6)
    expect(input().selectionEnd).toBe(11)
    expect(input().selectionDirection).toBe('backward')
    redo()
    input().setSelectionRange(0, 6)
    edit('日本語 😀', 'deleteByCut', 0)
    undo()
    expect(input()).toHaveValue('hello 日本語 😀')
    expect(input().selectionStart).toBe(0)
    expect(input().selectionEnd).toBe(6)
  })

  it('clears redo when a new edit follows undo', () => {
    render(<Editor />)
    edit('First', 'insertFromPaste')
    undo()
    edit('Different', 'insertFromPaste')
    expect(screen.getByRole('button', { name: 'Redo', exact: true })).toBeDisabled()
    redo()
    expect(input()).toHaveValue('Different')
  })

  it.each([
    { key: 'z', ctrlKey: true }, { key: 'z', metaKey: true },
  ])('supports undo with $ctrlKey/$metaKey modifiers', shortcut => {
    render(<Editor />)
    edit('Draft', 'insertFromPaste')
    fireEvent.keyDown(input(), shortcut)
    expect(input()).toHaveValue('')
    fireEvent.keyDown(input(), { ...shortcut, shiftKey: true })
    expect(input()).toHaveValue('Draft')
  })

  it('supports Undo/Redo buttons and preserves history across preview changes', () => {
    render(<Editor initial="hello" />)
    input().setSelectionRange(0, 5)
    fireEvent.click(screen.getByRole('button', { name: 'Bold' }))
    fireEvent.click(screen.getByRole('tab', { name: 'Preview' }))
    expect(screen.getByRole('region')).toHaveTextContent('hello')
    fireEvent.click(screen.getByRole('tab', { name: 'Write' }))
    fireEvent.click(screen.getByRole('button', { name: 'Undo', exact: true }))
    expect(input()).toHaveValue('hello')
    expect(input()).toHaveFocus()
    fireEvent.click(screen.getByRole('button', { name: 'Redo', exact: true }))
    expect(input()).toHaveValue('**hello**')
  })

  it('handles cancelable native history requests', () => {
    render(<Editor />)
    edit('Draft', 'insertFromPaste')
    const request = new InputEvent('beforeinput', { bubbles: true, cancelable: true, inputType: 'historyUndo' })
    fireEvent(input(), request)
    expect(request.defaultPrevented).toBe(true)
    expect(input()).toHaveValue('')
    fireEvent(input(), new InputEvent('beforeinput', { bubbles: true, cancelable: true, inputType: 'historyRedo' }))
    expect(input()).toHaveValue('Draft')
  })

  it('overrides native history input when beforeinput was not cancelable or was omitted', () => {
    render(<Editor />)
    edit('First', 'insertFromPaste')
    edit('Second', 'insertFromPaste')
    fireEvent.input(input(), { target: { value: 'Wrong native undo' }, inputType: 'historyUndo' })
    expect(input()).toHaveValue('First')
    fireEvent.input(input(), { target: { value: 'Wrong native redo' }, inputType: 'historyRedo' })
    expect(input()).toHaveValue('Second')
    undo()
    undo()
    fireEvent.input(input(), { target: { value: 'Stale native history' }, inputType: 'historyUndo' })
    expect(input()).toHaveValue('')
  })

  it.each([
    ['omitted', true], ['omitted', false],
    ['non-cancelable', true], ['non-cancelable', false],
  ] as const)('synchronizes native history once with %s beforeinput and matching value %s', (beforeInput, matchingValue) => {
    const change = vi.fn()
    function ControlledEditor() {
      const [value, setValue] = useState('First')
      return <MarkdownEditor aria-label="Content" value={value} onChange={event => {
        change(event.target.value)
        setValue(event.target.value)
      }} />
    }
    render(<ControlledEditor />)
    input().setSelectionRange(0, 5, 'backward')
    edit('Second', 'insertFromPaste')
    change.mockClear()

    function nativeHistory(inputType: string, value: string) {
      if (beforeInput === 'non-cancelable') {
        fireEvent(input(), new InputEvent('beforeinput', { bubbles: true, cancelable: false, inputType }))
      }
      fireEvent.input(input(), { target: { value }, inputType })
    }

    nativeHistory('historyUndo', matchingValue ? 'First' : 'Wrong native undo')
    expect(input()).toHaveValue('First')
    expect(input().selectionStart).toBe(0)
    expect(input().selectionEnd).toBe(5)
    expect(input().selectionDirection).toBe('backward')
    expect(change).toHaveBeenCalledExactlyOnceWith('First')

    nativeHistory('historyRedo', matchingValue ? 'Second' : 'Wrong native redo')
    expect(input()).toHaveValue('Second')
    expect(change).toHaveBeenCalledTimes(2)
    expect(change).toHaveBeenLastCalledWith('Second')
    undo()
    expect(input()).toHaveValue('First')
    redo()
    expect(input()).toHaveValue('Second')
    expect(change).toHaveBeenCalledTimes(4)
  })

  it.each([
    ['omitted', 'historyUndo'], ['omitted', 'historyRedo'],
    ['non-cancelable', 'historyUndo'], ['non-cancelable', 'historyRedo'],
  ] as const)('records follow-up edits after %s beforeinput and %s', (beforeInput, inputType) => {
    const change = vi.fn()
    function ControlledEditor() {
      const [value, setValue] = useState('First')
      return <>
        <MarkdownEditor aria-label="Content" value={value} onChange={event => {
          change(event.target.value)
          setValue(event.target.value)
        }} />
        <output aria-label="Draft value">{value}</output>
      </>
    }
    render(<ControlledEditor />)
    input().focus()
    edit('Second', 'insertFromPaste')
    if (inputType === 'historyRedo') undo()
    if (beforeInput === 'non-cancelable') {
      fireEvent(input(), new InputEvent('beforeinput', { bubbles: true, cancelable: false, inputType }))
    }
    fireEvent.input(input(), { target: { value: '' }, inputType })
    const restored = inputType === 'historyUndo' ? 'First' : 'Second'
    expect(input()).toHaveValue(restored)
    expect(screen.getByLabelText('Draft value')).toHaveTextContent(restored)
    change.mockClear()

    input().setSelectionRange(0, restored.length)
    edit('', 'deleteContentBackward')
    expect(input()).toHaveValue('')
    expect(screen.getByLabelText('Draft value')).toBeEmptyDOMElement()
    expect(change).toHaveBeenCalledExactlyOnceWith('')
    undo()
    expect(input()).toHaveValue(restored)
    expect(screen.getByLabelText('Draft value')).toHaveTextContent(restored)
    redo()
    expect(input()).toHaveValue('')
    expect(screen.getByLabelText('Draft value')).toBeEmptyDOMElement()
    expect(change).toHaveBeenCalledTimes(3)
  })

  it('keeps composition candidates together as one undo step', () => {
    render(<Editor initial="Before " />)
    input().setSelectionRange(7, 7)
    fireEvent.compositionStart(input())
    edit('Before に', 'insertCompositionText', 8, 8, true)
    edit('Before 日本語', 'insertCompositionText', 10, 10, true)
    expect(screen.getByRole('button', { name: 'Bold' })).toBeDisabled()
    fireEvent.keyDown(input(), { key: 'z', ctrlKey: true, isComposing: true })
    expect(input()).toHaveValue('Before 日本語')
    fireEvent.compositionEnd(input(), { data: '日本語' })
    // Browsers may deliver a final input event after compositionend.
    fireEvent.input(input(), { target: { value: 'Before 日本語' }, inputType: 'insertText' })
    undo()
    expect(input()).toHaveValue('Before ')
    expect(input().selectionStart).toBe(7)
    redo()
    expect(input()).toHaveValue('Before 日本語')
  })

  it('does not create a history entry for canceled composition', () => {
    render(<Editor initial="Original" />)
    fireEvent.compositionStart(input())
    edit('Candidate', 'insertCompositionText', 9, 9, true)
    edit('Original', 'insertCompositionText', 8, 8, true)
    fireEvent.compositionEnd(input(), { data: '' })
    expect(screen.getByRole('button', { name: 'Undo', exact: true })).toBeDisabled()
  })

  it('resets history when an external reload replaces the draft, including during composition', () => {
    render(<Editor initial="Original" />)
    edit('Local edit', 'insertFromPaste')
    undo()
    expect(screen.getByRole('button', { name: 'Redo', exact: true })).toBeEnabled()
    fireEvent.compositionStart(input())
    edit('Candidate', 'insertCompositionText', 9, 9, true)
    fireEvent.click(screen.getByRole('button', { name: 'Reload draft' }))
    expect(input()).toHaveValue('Server replacement')
    fireEvent.compositionEnd(input(), { data: 'Candidate' })
    expect(screen.getByRole('button', { name: 'Undo', exact: true })).toBeDisabled()
    expect(screen.getByRole('button', { name: 'Redo', exact: true })).toBeDisabled()
    undo()
    expect(input()).toHaveValue('Server replacement')
  })

  it('preserves normalized text and selection through a CRLF formatting undo/redo', () => {
    render(<Editor initial={'Before\r\nhello\r\nAfter'} />)
    input().setSelectionRange(7, 12)
    fireEvent.click(screen.getByRole('button', { name: 'Bold' }))
    undo()
    expect(input()).toHaveValue('Before\nhello\nAfter')
    expect(input().selectionStart).toBe(7)
    expect(input().selectionEnd).toBe(12)
    redo()
    expect(input()).toHaveValue('Before\n**hello**\nAfter')
  })

  it.each(['disabled', 'readOnly'] as const)('does not apply history while %s', restriction => {
    const view = render(<Editor />)
    edit('Draft', 'insertFromPaste')
    view.rerender(<Editor {...{ [restriction]: true }} />)
    expect(screen.getByRole('button', { name: 'Undo', exact: true })).toBeDisabled()
    undo()
    expect(input()).toHaveValue('Draft')
    view.rerender(<Editor />)
    undo()
    expect(input()).toHaveValue('')
  })

  it('keeps independent histories for different editors', () => {
    function Pair() {
      const [left, setLeft] = useState('Left')
      const [right, setRight] = useState('Right')
      return <><MarkdownEditor aria-label="Left" value={left} onChange={event => setLeft(event.target.value)} />
        <MarkdownEditor aria-label="Right" value={right} onChange={event => setRight(event.target.value)} /></>
    }
    render(<Pair />)
    const left = screen.getByRole('textbox', { name: 'Left' }) as HTMLTextAreaElement
    const right = screen.getByRole('textbox', { name: 'Right' })
    left.setSelectionRange(0, 4)
    fireEvent.click(within(left.closest('.markdown-editor') as HTMLElement).getByRole('button', { name: 'Bold' }))
    expect(within(right.closest('.markdown-editor') as HTMLElement).getByRole('button', { name: 'Undo', exact: true })).toBeDisabled()
    fireEvent.keyDown(left, { key: 'z', ctrlKey: true })
    expect(left).toHaveValue('Left')
    expect(right).toHaveValue('Right')
  })

  it('bounds history to the most recent 100 edit steps', () => {
    render(<Editor initial="Start" />)
    for (let index = 1; index <= 101; index++) edit(String(index), 'insertFromPaste')
    for (let index = 0; index < 100; index++) undo()
    expect(input()).toHaveValue('1')
    expect(screen.getByRole('button', { name: 'Undo', exact: true })).toBeDisabled()
  })

  it('preserves history when props rerender with an unchanged draft', () => {
    const view = render(<Editor />)
    edit('Draft', 'insertFromPaste')
    act(() => view.rerender(<Editor />))
    undo()
    expect(input()).toHaveValue('')
  })
})
