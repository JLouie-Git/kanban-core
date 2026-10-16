export type StatusOutcome = 'None' | 'Completed' | 'Cancelled' | 'Rejected'

export function isTerminalOutcome(outcome: StatusOutcome | undefined) {
  return outcome === 'Completed' || outcome === 'Cancelled' || outcome === 'Rejected'
}

export function getOutcomeLabel(outcome: StatusOutcome | undefined) {
  return outcome ?? 'None'
}
