import { useCallback, useLayoutEffect, useRef, useState, type ComponentProps, type KeyboardEvent, type RefObject } from 'react'

export type MarkdownSnapshot = {
  value: string
  start: number
  end: number
  direction: 'forward' | 'backward' | 'none'
}

type Edit = { before: MarkdownSnapshot; after: MarkdownSnapshot }
type History = { past: Edit[]; future: Edit[]; group: { type: string; at: number } | null }
type TextareaProps = ComponentProps<'textarea'>
type HistoryOptions = Pick<TextareaProps, 'disabled' | 'readOnly' | 'maxLength' | 'onChange' | 'onSelect' | 'onBlur' | 'onCompositionStart' | 'onCompositionEnd'> & {
  value: string
  textareaRef: RefObject<HTMLTextAreaElement | null>
}

const HISTORY_LIMIT = 100
const TYPING_GROUP_DELAY_MS = 1000
const GROUPED_INPUT_TYPES = new Set(['insertText', 'deleteContentBackward', 'deleteContentForward'])

function snapshot(textarea: HTMLTextAreaElement): MarkdownSnapshot {
  return { value: textarea.value, start: textarea.selectionStart, end: textarea.selectionEnd, direction: textarea.selectionDirection }
}

function sameSelection(left: MarkdownSnapshot, right: MarkdownSnapshot) {
  return left.start === right.start && left.end === right.end && left.direction === right.direction
}

export function useMarkdownHistory({ value, textareaRef, disabled, readOnly, maxLength, onChange, onSelect, onBlur, onCompositionStart, onCompositionEnd }: HistoryOptions) {
  const history = useRef<History>({ past: [], future: [], group: null })
  const current = useRef<MarkdownSnapshot | null>(null)
  const compositionStart = useRef<MarkdownSnapshot | null>(null)
  const pendingInputType = useRef('')
  const applying = useRef(false)
  const previousMaxLength = useRef(maxLength)
  const [isComposing, setIsComposing] = useState(false)
  const [availability, setAvailability] = useState({ canUndo: false, canRedo: false })

  const updateAvailability = useCallback(() => {
    const canUndo = history.current.past.length > 0
    const canRedo = history.current.future.length > 0
    setAvailability(previous => previous.canUndo === canUndo && previous.canRedo === canRedo
      ? previous : { canUndo, canRedo })
  }, [])

  const record = useCallback((before: MarkdownSnapshot, after: MarkdownSnapshot, inputType = '') => {
    if (before.value === after.value) return
    const state = history.current
    const previous = state.past.at(-1)
    const now = Date.now()
    const groupable = GROUPED_INPUT_TYPES.has(inputType)
    const canMerge = groupable && state.group?.type === inputType
      && now - state.group.at <= TYPING_GROUP_DELAY_MS && state.future.length === 0
      && before.start === before.end && previous?.after.value === before.value
      && sameSelection(previous.after, before)
    if (canMerge && previous) previous.after = after
    else {
      state.past.push({ before, after })
      if (state.past.length > HISTORY_LIMIT) state.past.shift()
    }
    state.future = []
    state.group = groupable ? { type: inputType, at: now } : null
    updateAvailability()
  }, [updateAvailability])

  const apply = useCallback((next: MarkdownSnapshot, changeEvent?: React.ChangeEvent<HTMLTextAreaElement>) => {
    const textarea = textareaRef.current
    if (!textarea) return
    current.current = next
    pendingInputType.current = ''
    applying.current = true
    try {
      if (changeEvent) {
        // Keep React's value tracking in sync before forwarding the existing change event.
        textarea.value = next.value
      } else {
        Object.getOwnPropertyDescriptor(HTMLTextAreaElement.prototype, 'value')!.set!.call(textarea, next.value)
      }
      textarea.focus()
      textarea.setSelectionRange(next.start, next.end, next.direction)
      if (changeEvent) {
        // React skips a second input event if native undo already supplied the target value.
        onChange?.(changeEvent)
      } else {
        // Toolbar and keyboard changes still run the controlled form's normal input handler.
        textarea.dispatchEvent(new Event('input', { bubbles: true }))
      }
    } finally {
      applying.current = false
    }
  }, [onChange, textareaRef])

  const restore = useCallback((direction: 'undo' | 'redo', changeEvent?: React.ChangeEvent<HTMLTextAreaElement>) => {
    if (disabled || readOnly || compositionStart.current) return false
    const state = history.current
    const entry = direction === 'undo' ? state.past.pop() : state.future.pop()
    state.group = null
    if (!entry) return false
    if (direction === 'undo') state.future.push(entry)
    else state.past.push(entry)
    apply(direction === 'undo' ? entry.before : entry.after, changeEvent)
    updateAvailability()
    return true
  }, [apply, disabled, readOnly, updateAvailability])

  const finishComposition = useCallback(() => {
    const textarea = textareaRef.current
    const before = compositionStart.current
    if (!textarea || !before) return
    const after = snapshot(textarea)
    compositionStart.current = null
    current.current = after
    pendingInputType.current = ''
    record(before, after)
    setIsComposing(false)
  }, [record, textareaRef])

  // Reset only when a parent replaces the draft (reload, reviewed update, successful save).
  useLayoutEffect(() => {
    const textarea = textareaRef.current
    if (!textarea) return
    const next = snapshot(textarea)
    if (current.current && (current.current.value !== next.value || previousMaxLength.current !== maxLength)) {
      history.current = { past: [], future: [], group: null }
      compositionStart.current = null
      pendingInputType.current = ''
      setIsComposing(false)
      updateAvailability()
    }
    current.current = next
    previousMaxLength.current = maxLength
  }, [value, maxLength, availability, isComposing, textareaRef, updateAvailability])

  useLayoutEffect(() => {
    const textarea = textareaRef.current
    if (!textarea) return
    function beforeInput(event: InputEvent) {
      if (applying.current || event.defaultPrevented) return
      if (event.inputType === 'historyUndo' || event.inputType === 'historyRedo') {
        if (event.cancelable && !compositionStart.current) {
          event.preventDefault()
          restore(event.inputType === 'historyUndo' ? 'undo' : 'redo')
        }
        return
      }
      const before = snapshot(textarea!)
      if (current.current && !sameSelection(current.current, before)) history.current.group = null
      current.current = before
      pendingInputType.current = event.inputType
    }
    textarea.addEventListener('beforeinput', beforeInput)
    return () => textarea.removeEventListener('beforeinput', beforeInput)
  }, [restore, textareaRef])

  function replace(next: MarkdownSnapshot) {
    const textarea = textareaRef.current
    if (!textarea || disabled || readOnly || compositionStart.current) return
    record(snapshot(textarea), next)
    apply(next)
  }

  function handleChange(event: React.ChangeEvent<HTMLTextAreaElement>) {
    const after = snapshot(event.currentTarget)
    const nativeEvent = event.nativeEvent as InputEvent
    const inputType = nativeEvent.inputType || pendingInputType.current
    pendingInputType.current = ''
    if (!applying.current && !compositionStart.current && (inputType === 'historyUndo' || inputType === 'historyRedo')) {
      // Some browsers omit beforeinput or make it non-cancelable. Override their native undo.
      if (!restore(inputType === 'historyUndo' ? 'undo' : 'redo', event) && current.current) apply(current.current, event)
      return
    }
    if (!applying.current && !compositionStart.current && current.current) record(current.current, after, inputType)
    current.current = after
    onChange?.(event)
  }

  function handleKeyDown(event: KeyboardEvent<HTMLDivElement>) {
    if (event.defaultPrevented || event.altKey || !(event.ctrlKey || event.metaKey)) return
    if (event.nativeEvent.isComposing || compositionStart.current || disabled || readOnly) return
    const key = event.key.toLowerCase()
    if (key !== 'z' && key !== 'y') return
    event.preventDefault()
    restore(key === 'y' || event.shiftKey ? 'redo' : 'undo')
  }

  return {
    ...availability, isComposing, replace, restore, handleKeyDown,
    textareaHandlers: {
      onChange: handleChange,
      onSelect: (event: React.SyntheticEvent<HTMLTextAreaElement>) => {
        const next = snapshot(event.currentTarget)
        if (current.current?.value === next.value && !sameSelection(current.current, next)) history.current.group = null
        current.current = next
        onSelect?.(event)
      },
      onCompositionStart: (event: React.CompositionEvent<HTMLTextAreaElement>) => {
        compositionStart.current = snapshot(event.currentTarget)
        history.current.group = null
        setIsComposing(true)
        onCompositionStart?.(event)
      },
      onCompositionEnd: (event: React.CompositionEvent<HTMLTextAreaElement>) => {
        finishComposition()
        onCompositionEnd?.(event)
      },
      onBlur: (event: React.FocusEvent<HTMLTextAreaElement>) => {
        finishComposition()
        history.current.group = null
        onBlur?.(event)
      },
    },
  }
}
