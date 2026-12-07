import { describe, expect, it } from 'vitest'
import { pastEndUndecided, suggestedTitle, type Category } from './contracts'

const cat = (id: number, parentId: number | null, name: string) => ({ id, parentId, name, isActive: true }) as Category
const categories = [cat(1, null, 'Packaging'), cat(2, 1, 'Casings'), cat(3, 2, 'Collagen Casing'), cat(4, 2, 'Other'), cat(5, 1, 'Trays')]

describe('the suggested title (D-131)', () => {
  it('is Supplier_Agreement type_the lowest level picked', () => {
    expect(suggestedTitle('Acme Casings', 'Supply Agreement', 3, categories)).toBe('Acme Casings_Supply Agreement_Collagen Casing')
    expect(suggestedTitle('Acme Trays', 'Supply Agreement', 5, categories)).toBe('Acme Trays_Supply Agreement_Trays')
  })
  it('uses the category when the subcategory is just "Other"', () => {
    expect(suggestedTitle('Acme', 'Supply Agreement', 4, categories)).toBe('Acme_Supply Agreement_Casings')
  })
  it('leaves out what isn\'t chosen yet', () => {
    expect(suggestedTitle('Acme', undefined, null, categories)).toBe('Acme')
    expect(suggestedTitle(undefined, null, null, categories)).toBe('')
  })
})

describe('past its end date with no decision (D-149)', () => {
  const k = { stage: 'Effective', endDate: '2020-01-31', isEvergreen: false, continuesUntilReplaced: false, rollsOn: false, renewalDecision: null }
  it('gives the end date of an Effective contract past it with no decision', () => {
    expect(pastEndUndecided(k)).toBe('2020-01-31')
  })
  it('leaves out decided, continuing, rolling, evergreen, not yet ended and not Effective', () => {
    expect(pastEndUndecided({ ...k, renewalDecision: 'Renew' })).toBeNull()
    expect(pastEndUndecided({ ...k, continuesUntilReplaced: true })).toBeNull()
    expect(pastEndUndecided({ ...k, rollsOn: true })).toBeNull()
    expect(pastEndUndecided({ ...k, isEvergreen: true })).toBeNull()
    expect(pastEndUndecided({ ...k, endDate: '2999-01-31' })).toBeNull()
    expect(pastEndUndecided({ ...k, stage: 'Ended' })).toBeNull()
  })
})
