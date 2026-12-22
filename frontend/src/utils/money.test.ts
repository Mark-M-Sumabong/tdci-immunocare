import { describe, expect, it } from 'vitest'
import { formatMoney, formatPercentText, percentTenths } from './money.ts'

describe('formatMoney', () => {
  it('formats pesos in the en-PH style', () => {
    expect(formatMoney({ amount: '8200.00', currency: 'PHP' })).toBe('₱8,200.00')
    expect(formatMoney({ amount: '0.00', currency: 'PHP' })).toBe('₱0.00')
    expect(formatMoney({ amount: '999.99', currency: 'PHP' })).toBe('₱999.99')
    expect(formatMoney({ amount: '1234567.05', currency: 'PHP' })).toBe('₱1,234,567.05')
  })

  it('keeps every digit the server sent, beyond what a float can hold', () => {
    expect(formatMoney({ amount: '9999999999999999.99', currency: 'PHP' })).toBe('₱9,999,999,999,999,999.99')
    expect(formatMoney({ amount: '0.10', currency: 'PHP' })).toBe('₱0.10')
  })

  it('signs a negative amount, but not a negative zero', () => {
    expect(formatMoney({ amount: '-300.00', currency: 'PHP' })).toBe('-₱300.00')
    expect(formatMoney({ amount: '-0.00', currency: 'PHP' })).toBe('₱0.00')
  })

  it('drops leading zeros only', () => {
    expect(formatMoney({ amount: '0005.00', currency: 'PHP' })).toBe('₱5.00')
  })

  it('places another currency as en-PH does', () => {
    expect(formatMoney({ amount: '1500.50', currency: 'USD' })).toMatch(/^\D+1,500\.50$/)
  })

  it('shows what it cannot read as it came, never a guess', () => {
    expect(formatMoney({ amount: '8200', currency: 'PHP' })).toBe('PHP 8200')
    expect(formatMoney({ amount: '8200.5', currency: 'PHP' })).toBe('PHP 8200.5')
    expect(formatMoney({ amount: '1e3', currency: 'PHP' })).toBe('PHP 1e3')
    expect(formatMoney({ amount: '8200.00', currency: 'P' })).toBe('P 8200.00')
  })
})

describe('formatPercentText', () => {
  it('adds the sign to the server one-decimal text', () => {
    expect(formatPercentText('83.3')).toBe('83.3%')
    expect(formatPercentText('0.0')).toBe('0.0%')
    expect(formatPercentText('100.0')).toBe('100.0%')
  })

  it('leaves anything else as it came', () => {
    expect(formatPercentText('83')).toBe('83')
  })
})

describe('percentTenths', () => {
  it('reads tenths from the text', () => {
    expect(percentTenths('83.3')).toBe(833)
    expect(percentTenths('0.0')).toBe(0)
    expect(percentTenths('100.0')).toBe(1000)
  })

  it('refuses what is not a one-decimal share', () => {
    expect(percentTenths('100.1')).toBeNull()
    expect(percentTenths('-1.0')).toBeNull()
    expect(percentTenths('8.33')).toBeNull()
    expect(percentTenths('')).toBeNull()
  })
})
